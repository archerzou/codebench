using System.Text.Json;
using CodeBench.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging.Abstractions;
using Web.Api.Database;
using Web.Api.Features.Problems;
using Web.Api.Features.Progress;
using Web.Api.Features.Submissions;
using Web.Api.Messaging;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;
using static Web.Api.UnitTests.Submissions.SubmissionTestData;

namespace Web.Api.UnitTests.Messaging;

/// <summary>2.6: one result → verdict + per-test rows + progress in one save; idempotent; the worker can't unhide a test.</summary>
public sealed class GradeResultRecorderTests : BaseHandlerTest
{
    private static readonly Guid UserId = Guid.NewGuid();

    private static (GradeResultRecorder Recorder, HybridCache Cache) Recorder(ApplicationDbContext db)
    {
        HybridCache cache = CreateCache();
        return (new GradeResultRecorder(db, cache, Clock(), NullLogger<GradeResultRecorder>.Instance), cache);
    }

    private static async Task<(Problem Problem, Submission Submission)> PendingAsync(
        ApplicationDbContext db, SubmissionKind kind = SubmissionKind.Submit, Guid? userId = null)
    {
        Problem problem = await AddAsync(db, Content($"p-{Guid.NewGuid():N}"[..20]), ProblemStatus.Published,
            Test("Example"), Test("Secret", hidden: true));
        var submission = Submission.Create(
            kind == SubmissionKind.Run ? userId : userId ?? UserId, problem.Id, 1, kind, "code", Now);
        db.Submissions.Add(submission);
        await db.SaveChangesAsync();
        return (problem, submission);
    }

    private static TestOutcome Outcome(string name, bool passed = true, long micros = 5, long bytes = 0, string? message = null) =>
        new(name, passed, micros, bytes, message, null);

    private static GradeCompleted Result(Guid submissionId, string verdict, params TestOutcome[] tests) =>
        new(submissionId, verdict, null, tests, DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task RecordAsync_Should_SaveVerdictTestResultsAndProgress_When_SubmitIsPending()
    {
        using ApplicationDbContext db = CreateDbContext();
        (Problem problem, Submission submission) = await PendingAsync(db);
        (GradeResultRecorder recorder, _) = Recorder(db);

        GradeResultRecorder.Outcome outcome = await recorder.RecordAsync(
            new GradeCompleted(submission.Id, Verdicts.Accepted, "warning CS0168",
                [Outcome("Example"), new TestOutcome("Secret", true, 9, 64, "ok", JsonElement.Parse("""{"n":1}"""))],
                DateTimeOffset.UnixEpoch),
            CancellationToken.None);

        outcome.ShouldBe(GradeResultRecorder.Outcome.Graded);
        Submission stored = await db.Submissions.SingleAsync(s => s.Id == submission.Id);
        stored.Status.ShouldBe(SubmissionStatus.Graded);
        stored.Verdict.ShouldBe(Verdict.Accepted);
        stored.CompilerOutput.ShouldBe("warning CS0168");
        stored.GradedAt.ShouldBe(Now);   // the API's clock, not the worker's CompletedAt

        List<SubmissionTestResult> results = await db.SubmissionTestResults.Where(r => r.SubmissionId == submission.Id).ToListAsync();
        results.Select(r => r.TestName).ShouldBe(["Example", "Secret"], ignoreOrder: true);
        results.Single(r => r.TestName == "Secret").DetailsJson.ShouldNotBeNull().ShouldContain("\"n\"");

        UserProblemProgress progress = await db.UserProblemProgress.SingleAsync(p => p.UserId == UserId && p.ProblemId == problem.Id);
        progress.Attempts.ShouldBe(1);
        progress.SolvedAt.ShouldBe(Now);
    }

    [Fact]
    public async Task RecordAsync_Should_TakeHiddenFromTheApiAndHideUnknownNames_When_RecordingTests()
    {
        using ApplicationDbContext db = CreateDbContext();
        (_, Submission submission) = await PendingAsync(db);
        (GradeResultRecorder recorder, _) = Recorder(db);

        await recorder.RecordAsync(Result(submission.Id, Verdicts.WrongAnswer,
            Outcome("Example"), Outcome("Secret", passed: false), Outcome("Not in this version", passed: false)), CancellationToken.None);

        Dictionary<string, bool> hidden = await db.SubmissionTestResults.Where(r => r.SubmissionId == submission.Id)
            .ToDictionaryAsync(r => r.TestName, r => r.IsHidden);
        hidden["Example"].ShouldBeFalse();
        hidden["Secret"].ShouldBeTrue();               // from the API's TestCase, not the worker
        hidden["Not in this version"].ShouldBeTrue();  // unknown → redacted, never leaked
    }

    [Fact]
    public async Task RecordAsync_Should_ChangeNothing_When_TheResultIsRedelivered()
    {
        using ApplicationDbContext db = CreateDbContext();
        (Problem problem, Submission submission) = await PendingAsync(db);
        (GradeResultRecorder recorder, _) = Recorder(db);
        GradeCompleted result = Result(submission.Id, Verdicts.WrongAnswer, Outcome("Example", passed: false));

        await recorder.RecordAsync(result, CancellationToken.None);
        GradeResultRecorder.Outcome second = await recorder.RecordAsync(result with { Verdict = Verdicts.Accepted }, CancellationToken.None);

        second.ShouldBe(GradeResultRecorder.Outcome.AlreadyFinal);
        (await db.Submissions.SingleAsync(s => s.Id == submission.Id)).Verdict.ShouldBe(Verdict.WrongAnswer);   // first wins
        (await db.SubmissionTestResults.CountAsync(r => r.SubmissionId == submission.Id)).ShouldBe(1);
        (await db.UserProblemProgress.SingleAsync(p => p.ProblemId == problem.Id)).Attempts.ShouldBe(1);
    }

    [Fact]
    public async Task RecordAsync_Should_ChangeNothing_When_SubmissionAlreadyFailed()
    {
        using ApplicationDbContext db = CreateDbContext();
        (_, Submission submission) = await PendingAsync(db);
        submission.MarkFailed(Now);
        await db.SaveChangesAsync();
        (GradeResultRecorder recorder, _) = Recorder(db);

        (await recorder.RecordAsync(Result(submission.Id, Verdicts.Accepted), CancellationToken.None))
            .ShouldBe(GradeResultRecorder.Outcome.AlreadyFinal);
        (await db.Submissions.SingleAsync(s => s.Id == submission.Id)).Status.ShouldBe(SubmissionStatus.Failed);
    }

    [Fact]
    public async Task RecordAsync_Should_ReportUnknownSubmission_When_IdDoesNotExist()
    {
        using ApplicationDbContext db = CreateDbContext();
        (GradeResultRecorder recorder, _) = Recorder(db);

        (await recorder.RecordAsync(Result(Guid.NewGuid(), Verdicts.Accepted), CancellationToken.None))
            .ShouldBe(GradeResultRecorder.Outcome.UnknownSubmission);
    }

    [Fact]
    public async Task RecordAsync_Should_FailTheSubmission_When_VerdictIsUnknown()
    {
        using ApplicationDbContext db = CreateDbContext();
        (_, Submission submission) = await PendingAsync(db);
        (GradeResultRecorder recorder, _) = Recorder(db);

        GradeResultRecorder.Outcome outcome = await recorder.RecordAsync(Result(submission.Id, "Exploded"), CancellationToken.None);

        outcome.ShouldBe(GradeResultRecorder.Outcome.FailedUnknownVerdict);
        (await db.Submissions.SingleAsync(s => s.Id == submission.Id)).Status.ShouldBe(SubmissionStatus.Failed);
        (await db.UserProblemProgress.AnyAsync()).ShouldBeFalse();
    }

    [Theory]
    [InlineData(SubmissionKind.Run, Verdicts.Accepted)]          // runs are practice, not attempts
    [InlineData(SubmissionKind.Submit, Verdicts.InternalError)]  // our failure, not the learner's attempt
    public async Task RecordAsync_Should_NotTouchProgress_When_ItIsNotAnAttempt(SubmissionKind kind, string verdict)
    {
        using ApplicationDbContext db = CreateDbContext();
        (_, Submission submission) = await PendingAsync(db, kind, UserId);
        (GradeResultRecorder recorder, _) = Recorder(db);

        (await recorder.RecordAsync(Result(submission.Id, verdict), CancellationToken.None)).ShouldBe(GradeResultRecorder.Outcome.Graded);

        (await db.UserProblemProgress.AnyAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task RecordAsync_Should_CountTheNextAttempt_When_ProgressExists()
    {
        using ApplicationDbContext db = CreateDbContext();
        (Problem problem, Submission first) = await PendingAsync(db);
        var second = Submission.Create(UserId, problem.Id, 1, SubmissionKind.Submit, "code", Now);
        db.Submissions.Add(second);
        await db.SaveChangesAsync();
        (GradeResultRecorder recorder, _) = Recorder(db);

        await recorder.RecordAsync(Result(first.Id, Verdicts.WrongAnswer), CancellationToken.None);
        await recorder.RecordAsync(Result(second.Id, Verdicts.BudgetExceeded), CancellationToken.None);

        UserProblemProgress progress = await db.UserProblemProgress.SingleAsync(p => p.ProblemId == problem.Id);
        progress.Attempts.ShouldBe(2);
        progress.BestVerdict.ShouldBe(Verdict.BudgetExceeded);
        progress.SolvedAt.ShouldBeNull();
    }

    [Fact]
    public async Task RecordAsync_Should_SanitizeWorkerOutput_When_ItIsMalformed()
    {
        using ApplicationDbContext db = CreateDbContext();
        (_, Submission submission) = await PendingAsync(db);
        (GradeResultRecorder recorder, _) = Recorder(db);

        await recorder.RecordAsync(Result(submission.Id, Verdicts.WrongAnswer,
            Outcome("Example", micros: -3, bytes: -1),
            Outcome("Example", passed: false),                                        // repeated
            Outcome("  "),                                                            // blank
            Outcome(new string('x', SubmissionTestResult.MaxTestNameLength + 1))),    // oversized
            CancellationToken.None);

        SubmissionTestResult only = await db.SubmissionTestResults.SingleAsync(r => r.SubmissionId == submission.Id);
        only.TestName.ShouldBe("Example");
        only.Passed.ShouldBeTrue();          // the first one wins
        only.ElapsedMicros.ShouldBe(0);
        only.AllocatedBytes.ShouldBe(0);
    }

    [Fact]
    public async Task RecordAsync_Should_DropTheCachedProgress_When_Graded()
    {
        using ApplicationDbContext db = CreateDbContext();
        (_, Submission submission) = await PendingAsync(db);
        (GradeResultRecorder recorder, HybridCache cache) = Recorder(db);
        string key = ProgressCacheKeys.ForUser(UserId);
        await cache.SetAsync(key, "stale");

        await recorder.RecordAsync(Result(submission.Id, Verdicts.Accepted), CancellationToken.None);

        string value = await cache.GetOrCreateAsync(key, _ => ValueTask.FromResult("fresh"));
        value.ShouldBe("fresh");
    }

    [Theory]
    [InlineData("Accepted", true)]
    [InlineData("BudgetExceeded", true)]
    [InlineData("accepted", false)]   // exact names only (Contracts.Verdicts)
    [InlineData(" Accepted ", false)]  // Enum.TryParse would trim this; the contract doesn't
    [InlineData("Accepted\n", false)]
    [InlineData("4", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TryParseVerdict_Should_AcceptOnlyContractNames_When_Parsing(string? value, bool valid)
    {
        GradeResultRecorder.TryParseVerdict(value, out _).ShouldBe(valid);
    }

    [Fact]
    public async Task RecordAsync_Should_RedactEveryTest_When_TheProblemMovedToANewVersionMeanwhile()
    {
        // PR #62 review: v1 hides "Secret"; v2 (a published draft copy) makes a test of the same name visible. A late v1
        // result must not take v2's flag and expose v1's hidden expected / actual values.
        using ApplicationDbContext db = CreateDbContext();
        (Problem problem, Submission submission) = await PendingAsync(db);                         // v1, Secret hidden
        Problem copy = problem.CreateDraftCopy(problem.ToContent(), Now).Value;
        problem.PublishDraftCopy(copy, Now);                                                       // → v2
        (await db.TestCases.SingleAsync(t => t.ProblemId == problem.Id && t.Name == "Secret")).Update(Test("Secret", hidden: false));
        await db.SaveChangesAsync();
        problem.Version.ShouldBe(2);
        (GradeResultRecorder recorder, _) = Recorder(db);

        await recorder.RecordAsync(Result(submission.Id, "WrongAnswer", Outcome("Example"), Outcome("Secret", passed: false, message: "expected 42")),
            CancellationToken.None);

        (await db.SubmissionTestResults.AsNoTracking().Where(r => r.SubmissionId == submission.Id).Select(r => r.IsHidden).ToListAsync())
            .ShouldAllBe(hidden => hidden);
    }

    [Fact]
    public async Task RecordAsync_Should_RecordAValidationRunOnce_When_TheIdIsAValidation()
    {
        // 3A.4: an admin's validation comes back on results.graded under the validation's id.
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("draft-v"), ProblemStatus.Draft, Test("Example"), Test("Secret", hidden: true));
        var validation = ProblemValidation.Start(draft.Id, new string('a', 64), Now);
        db.ProblemValidations.Add(validation);
        await db.SaveChangesAsync();
        (GradeResultRecorder recorder, _) = Recorder(db);

        GradeResultRecorder.Outcome first = await recorder.RecordAsync(
            Result(validation.Id, "Accepted", Outcome("Example", micros: 40, bytes: 64), Outcome("Secret")), CancellationToken.None);
        GradeResultRecorder.Outcome again = await recorder.RecordAsync(Result(validation.Id, "WrongAnswer"), CancellationToken.None);

        first.ShouldBe(GradeResultRecorder.Outcome.Graded);
        again.ShouldBe(GradeResultRecorder.Outcome.AlreadyFinal);   // MQ-03: a redelivery changes nothing
        ProblemValidation stored = await db.ProblemValidations.AsNoTracking().SingleAsync();
        (stored.Status, stored.Verdict).ShouldBe((ProblemValidationStatus.Passed, (Verdict?)Verdict.Accepted));
        stored.ResultsJson.ShouldNotBeNull().ShouldContain("\"elapsedMicros\":40");
        stored.ResultsJson.ShouldContain("\"name\":\"Secret\",\"hidden\":true");
        (await db.Submissions.AnyAsync()).ShouldBeFalse();
        (await db.SubmissionTestResults.AnyAsync()).ShouldBeFalse();
    }
}
