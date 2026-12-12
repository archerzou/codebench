using CodeBench.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Web.Api.Database;
using Web.Api.Features.Problems;
using Web.Api.Features.Progress;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;
using Web.Api.Messaging;

namespace IntegrationTests.Database;

/// <summary>
/// The 2.1 schema against real Postgres (migration <c>Phase2_Submissions_Outbox</c>): enums as text, jsonb, check
/// constraints, keys, delete behaviours and the two required indexes (DM-03). EF InMemory can't see any of this.
/// </summary>
public sealed class SubmissionPersistenceTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    private static readonly DateTime Now = new(2026, 12, 6, 9, 0, 0, DateTimeKind.Utc);

    private ApplicationDbContext NewDbContext(out IServiceScope scope)
    {
        scope = Factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    }

    private static Problem PublishedProblem()
    {
        var problem = Problem.CreateDraft(new ProblemContent
        {
            Slug = $"p2-{Guid.NewGuid():N}"[..30],
            Title = "Phase 2 persistence",
            Track = Track.Algorithms,
            Difficulty = Difficulty.Easy,
            GraderKind = GraderKind.Algorithms,
            IsFree = true,
            Signature = "public int F()",
            StatementMarkdown = "Return 1.",
            StarterCode = "public class Solution { }",
            ReferenceSolution = "public class Solution { public int F() => 1; }"
        }, Now);
        problem.Publish(Now);
        return problem;
    }

    /// <summary>A published problem and a user, saved; returns their ids.</summary>
    private async Task<(Guid ProblemId, Guid UserId)> SeedAsync()
    {
        User user = await CreateUserAsync();
        Problem problem = PublishedProblem();
        ApplicationDbContext db = NewDbContext(out IServiceScope scope);
        using (scope)
        {
            db.Problems.Add(problem);
            await db.SaveChangesAsync();
        }

        return (problem.Id, user.Id);
    }

    [Fact]
    public async Task Submission_Should_RoundTripWithResults_When_Graded()
    {
        (Guid problemId, Guid userId) = await SeedAsync();
        var submission = Submission.Create(userId, problemId, 1, SubmissionKind.Submit, "public class Solution { }", Now);
        submission.MarkRunning();
        submission.MarkGraded(Verdict.BudgetExceeded, null, Now.AddSeconds(2));

        ApplicationDbContext write = NewDbContext(out IServiceScope writeScope);
        using (writeScope)
        {
            write.Submissions.Add(submission);
            write.SubmissionTestResults.Add(SubmissionTestResult.Create(submission.Id, new SubmissionTestResultContent
            {
                TestName = "Example",
                Passed = true,
                ElapsedMicros = 3,
                AllocatedBytes = 0
            }));
            write.SubmissionTestResults.Add(SubmissionTestResult.Create(submission.Id, new SubmissionTestResultContent
            {
                TestName = "200k elements",
                IsHidden = true,
                Passed = false,
                ElapsedMicros = 412,
                AllocatedBytes = 4096,
                Message = "Over the allocation budget",
                DetailsJson = """{"budgetBytes":1024}"""
            }));
            await write.SaveChangesAsync();
        }

        ApplicationDbContext read = NewDbContext(out IServiceScope readScope);
        using (readScope)
        {
            Submission stored = await read.Submissions.AsNoTracking().SingleAsync(s => s.Id == submission.Id);
            stored.Status.ShouldBe(SubmissionStatus.Graded);
            stored.Verdict.ShouldBe(Verdict.BudgetExceeded);
            stored.Kind.ShouldBe(SubmissionKind.Submit);
            stored.GradedAt.ShouldBe(Now.AddSeconds(2));

            List<SubmissionTestResult> results = await read.SubmissionTestResults.AsNoTracking()
                .Where(r => r.SubmissionId == submission.Id).OrderBy(r => r.TestName).ToListAsync();
            results.Select(r => r.TestName).ShouldBe(["200k elements", "Example"]);
            results[0].IsHidden.ShouldBeTrue();
            results[0].DetailsJson.ShouldNotBeNull().ShouldContain("\"budgetBytes\"");

            // Enums are stored as text (readable SQL, reorder-safe).
            string status = await read.Database.SqlQuery<string>($"SELECT status AS \"Value\" FROM submissions WHERE id = {submission.Id}").SingleAsync();
            status.ShouldBe("Graded");
        }
    }

    // An anonymous (user_id NULL) row in a state the entity refuses; each violates exactly one constraint.
    [Theory]
    [InlineData("ck_submissions_submit_has_user", "Submit", "Pending", false, 1)]
    [InlineData("ck_submissions_verdict_iff_graded", "Run", "Graded", true, 1)]
    [InlineData("ck_submissions_final_has_time", "Run", "Failed", false, 1)]
    [InlineData("ck_submissions_problem_version_positive", "Run", "Pending", false, 0)]
    public async Task Submission_Should_ViolateCheckConstraint_When_InvariantIsBypassed(
        string constraint, string kind, string status, bool hasGradedAt, int problemVersion)
    {
        (Guid problemId, _) = await SeedAsync();
        DateTime? gradedAt = hasGradedAt ? Now : null;
        ApplicationDbContext db = NewDbContext(out IServiceScope scope);
        using (scope)
        {
            // SQL, because the entity refuses these states before they reach the database.
            PostgresException error = await Should.ThrowAsync<PostgresException>(() => db.Database.ExecuteSqlAsync($"""
                INSERT INTO submissions (id, user_id, problem_id, kind, status, verdict, graded_at, problem_version, code, created_at)
                VALUES ({Guid.NewGuid()}, NULL, {problemId}, {kind}, {status}, NULL, {gradedAt}, {problemVersion}, 'code', {Now})
                """));

            error.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
            error.ConstraintName.ShouldBe(constraint);
        }
    }

    [Fact]
    public async Task Submission_Should_CascadeResultsButProtectTheProblem_When_Deleted()
    {
        (Guid problemId, Guid userId) = await SeedAsync();
        var submission = Submission.Create(userId, problemId, 1, SubmissionKind.Submit, "code", Now);
        ApplicationDbContext db = NewDbContext(out IServiceScope scope);
        using (scope)
        {
            db.Submissions.Add(submission);
            db.SubmissionTestResults.Add(SubmissionTestResult.Create(submission.Id, new SubmissionTestResultContent { TestName = "Example" }));
            await db.SaveChangesAsync();

            // A problem with submissions can't be deleted from under its history (Restrict).
            PostgresException restrict = await Should.ThrowAsync<PostgresException>(
                () => db.Problems.Where(p => p.Id == problemId).ExecuteDeleteAsync());
            restrict.SqlState.ShouldBe(PostgresErrorCodes.ForeignKeyViolation);

            // Deleting a submission takes its per-test results with it (Cascade).
            await db.Submissions.Where(s => s.Id == submission.Id).ExecuteDeleteAsync();
            (await db.SubmissionTestResults.CountAsync(r => r.SubmissionId == submission.Id)).ShouldBe(0);
        }
    }

    [Fact]
    public async Task SubmissionTestResult_Should_RejectDuplicateTestName_When_SameSubmission()
    {
        (Guid problemId, Guid userId) = await SeedAsync();
        var submission = Submission.Create(userId, problemId, 1, SubmissionKind.Submit, "code", Now);
        ApplicationDbContext db = NewDbContext(out IServiceScope scope);
        using (scope)
        {
            db.Submissions.Add(submission);
            await db.SaveChangesAsync();

            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO submission_test_results (submission_id, test_name, is_hidden, passed, elapsed_micros, allocated_bytes)
                VALUES ({submission.Id}, 'Example', false, true, 1, 0)
                """);
            PostgresException error = await Should.ThrowAsync<PostgresException>(() => db.Database.ExecuteSqlAsync($"""
                INSERT INTO submission_test_results (submission_id, test_name, is_hidden, passed, elapsed_micros, allocated_bytes)
                VALUES ({submission.Id}, 'Example', false, false, 2, 0)
                """));

            error.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation);
        }
    }

    [Fact]
    public async Task OutboxMessage_Should_RoundTripJsonbPayload_When_Saved()
    {
        var request = new GradeRequested(Guid.NewGuid(), "sum-of-evens", 1, "algorithms", true, "code", 10, 256);
        var message = OutboxMessage.Create(Subjects.SubmissionsCreated, request, Now);
        ApplicationDbContext db = NewDbContext(out IServiceScope scope);
        using (scope)
        {
            db.OutboxMessages.Add(message);
            await db.SaveChangesAsync();

            OutboxMessage stored = await db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == message.Id);
            stored.Type.ShouldBe(Subjects.SubmissionsCreated);
            stored.ProcessedAt.ShouldBeNull();

            // jsonb, so Postgres can read into it (e.g. for diagnostics).
            string slug = await db.Database.SqlQuery<string>(
                $"SELECT payload ->> 'problemSlug' AS \"Value\" FROM outbox_messages WHERE id = {message.Id}").SingleAsync();
            slug.ShouldBe("sum-of-evens");
        }
    }

    [Fact]
    public async Task Indexes_Should_Exist_When_MigrationIsApplied()
    {
        ApplicationDbContext db = NewDbContext(out IServiceScope scope);
        using (scope)
        {
            string unprocessed = await db.Database.SqlQuery<string>(
                $"SELECT indexdef AS \"Value\" FROM pg_indexes WHERE indexname = 'ix_outbox_messages_unprocessed'").SingleAsync();
            unprocessed.ShouldContain("(occurred_at)");
            unprocessed.ShouldContain("WHERE (processed_at IS NULL)");

            string byUser = await db.Database.SqlQuery<string>(
                $"SELECT indexdef AS \"Value\" FROM pg_indexes WHERE indexname = 'ix_submissions_user_id_created_at'").SingleAsync();
            byUser.ShouldContain("(user_id, created_at DESC)");
        }
    }

    [Fact]
    public async Task UserProblemProgress_Should_RoundTripAndRejectSecondRow_When_SameUserAndProblem()
    {
        (Guid problemId, Guid userId) = await SeedAsync();
        UserProblemProgress progress = UserProblemProgress.Start(userId, problemId, Verdict.Accepted, Now)!;
        ApplicationDbContext db = NewDbContext(out IServiceScope scope);
        using (scope)
        {
            db.UserProblemProgress.Add(progress);
            await db.SaveChangesAsync();

            UserProblemProgress stored = await db.UserProblemProgress.AsNoTracking()
                .SingleAsync(p => p.UserId == userId && p.ProblemId == problemId);
            stored.BestVerdict.ShouldBe(Verdict.Accepted);
            stored.Attempts.ShouldBe(1);
            stored.SolvedAt.ShouldBe(Now);

            PostgresException duplicate = await Should.ThrowAsync<PostgresException>(() => db.Database.ExecuteSqlAsync($"""
                INSERT INTO user_problem_progress (user_id, problem_id, best_verdict, attempts)
                VALUES ({userId}, {problemId}, 'WrongAnswer', 1)
                """));
            duplicate.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation);

            PostgresException solvedWithoutAccept = await Should.ThrowAsync<PostgresException>(() => db.Database.ExecuteSqlAsync($"""
                UPDATE user_problem_progress SET best_verdict = 'WrongAnswer' WHERE user_id = {userId} AND problem_id = {problemId}
                """));
            solvedWithoutAccept.ConstraintName.ShouldBe("ck_user_problem_progress_solved_means_accepted");
        }
    }

    [Fact]
    public async Task Submission_Should_LetOnlyOneWriterFinaliseIt_When_TwoSavesOverlap()
    {
        (Guid problemId, Guid userId) = await SeedAsync();
        var submission = Submission.Create(userId, problemId, 1, SubmissionKind.Submit, "code", Now);
        ApplicationDbContext seed = NewDbContext(out IServiceScope seedScope);
        using (seedScope)
        {
            seed.Submissions.Add(submission);
            await seed.SaveChangesAsync();
        }

        // Two deliveries (or a delivery and the stale sweep) both read it while Pending.
        ApplicationDbContext first = NewDbContext(out IServiceScope firstScope);
        ApplicationDbContext second = NewDbContext(out IServiceScope secondScope);
        using (firstScope)
        using (secondScope)
        {
            Submission a = await first.Submissions.SingleAsync(s => s.Id == submission.Id);
            Submission b = await second.Submissions.SingleAsync(s => s.Id == submission.Id);

            a.MarkGraded(Verdict.CompileError, "CS1002", Now.AddSeconds(1));   // no test rows: no key conflict to save us
            await first.SaveChangesAsync();
            b.MarkFailed(Now.AddSeconds(2));

            await Should.ThrowAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());   // xmin moved on
        }

        ApplicationDbContext read = NewDbContext(out IServiceScope readScope);
        using (readScope)
        {
            (await read.Submissions.AsNoTracking().SingleAsync(s => s.Id == submission.Id)).Status.ShouldBe(SubmissionStatus.Graded);
        }
    }

    [Fact]
    public async Task UserProblemProgress_Should_NotLoseAnAttempt_When_TwoUpdatesOverlap()
    {
        (Guid problemId, Guid userId) = await SeedAsync();
        ApplicationDbContext seed = NewDbContext(out IServiceScope seedScope);
        using (seedScope)
        {
            seed.UserProblemProgress.Add(UserProblemProgress.Start(userId, problemId, Verdict.WrongAnswer, Now)!);
            await seed.SaveChangesAsync();
        }

        ApplicationDbContext first = NewDbContext(out IServiceScope firstScope);
        ApplicationDbContext second = NewDbContext(out IServiceScope secondScope);
        using (firstScope)
        using (secondScope)
        {
            UserProblemProgress a = await first.UserProblemProgress.SingleAsync(p => p.UserId == userId && p.ProblemId == problemId);
            UserProblemProgress b = await second.UserProblemProgress.SingleAsync(p => p.UserId == userId && p.ProblemId == problemId);

            a.RecordAttempt(Verdict.WrongAnswer, Now.AddMinutes(1));   // Attempts 1 → 2
            await first.SaveChangesAsync();
            b.RecordAttempt(Verdict.Timeout, Now.AddMinutes(2));       // also 1 → 2: would overwrite the first

            // Rejected instead; the consumer naks, the redelivery reloads Attempts = 2 and records the 3rd.
            await Should.ThrowAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        }

        ApplicationDbContext read = NewDbContext(out IServiceScope readScope);
        using (readScope)
        {
            (await read.UserProblemProgress.AsNoTracking().SingleAsync(p => p.UserId == userId && p.ProblemId == problemId))
                .Attempts.ShouldBe(2);
        }
    }
}
