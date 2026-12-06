using System.Text.Json;
using CodeBench.Contracts;
using Microsoft.EntityFrameworkCore;
using Web.Api.Authentication;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;
using Web.Api.Messaging;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;
using static Web.Api.UnitTests.Submissions.SubmissionTestData;

namespace Web.Api.UnitTests.Submissions;

/// <summary>2.2.2 / 2.2.3: a Submit grades all tests, at most two in flight, submission + outbox row together (MQ-01).</summary>
public sealed class CreateSubmissionHandlerTests : BaseHandlerTest
{
    private const string Code = "public class Solution { public int Solve(int x) => x; }";

    private static Task<Result<Guid>> HandleAsync(ApplicationDbContext db, IUserContext user, Guid problemId, string code = Code) =>
        new CreateSubmission.Handler(db, user, new PermissionProvider(db, CreateCache()), Clock())
            .Handle(new CreateSubmission.Command(problemId, code), CancellationToken.None);

    [Fact]
    public async Task Handle_Should_SaveTheSubmissionAndItsOutboxRow_When_ProblemIsPublished()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("sum-of-evens"));
        (User user, IUserContext caller) = await SignedInAsync(db);

        Result<Guid> result = await HandleAsync(db, caller, problem.Id);

        result.IsSuccess.ShouldBeTrue();
        Submission submission = await db.Submissions.SingleAsync();
        submission.Id.ShouldBe(result.Value);
        submission.UserId.ShouldBe(user.Id);
        submission.Kind.ShouldBe(SubmissionKind.Submit);
        submission.Status.ShouldBe(SubmissionStatus.Pending);
        submission.ProblemVersion.ShouldBe(1);
        submission.CreatedAt.ShouldBe(Now);

        OutboxMessage message = await db.OutboxMessages.SingleAsync();
        message.Type.ShouldBe(Subjects.SubmissionsCreated);
        GradeRequested request = JsonSerializer.Deserialize<GradeRequested>(message.Payload, JsonSerializerOptions.Web)!;
        request.ShouldBe(new GradeRequested(submission.Id, "sum-of-evens", 1, "algorithms", IncludeHidden: true, Code, 10, 256));
    }

    [Theory]
    [InlineData(ProblemStatus.Draft)]
    [InlineData(ProblemStatus.Archived)]
    public async Task Handle_Should_ReturnNotFound_When_ProblemIsNotPublished(ProblemStatus status)
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("draft-one"), status);
        (_, IUserContext caller) = await SignedInAsync(db);

        Result<Guid> result = await HandleAsync(db, caller, problem.Id);

        result.Error.Code.ShouldBe("Problems.NotFound");
        (await db.Submissions.AnyAsync()).ShouldBeFalse();
        (await db.OutboxMessages.AnyAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_ProblemDoesNotExist()
    {
        using ApplicationDbContext db = CreateDbContext();
        (_, IUserContext caller) = await SignedInAsync(db);

        Result<Guid> result = await HandleAsync(db, caller, Guid.NewGuid());

        result.Error.Type.ShouldBe(ErrorType.NotFound);
    }

    [Theory]
    [InlineData(Role.Learner, Plan.Free, false)]
    [InlineData(Role.Learner, Plan.Pro, true)]
    [InlineData(Role.Author, Plan.Free, true)]
    public async Task Handle_Should_OnlyAcceptProProblems_When_CallerCanOpenThem(Role role, Plan plan, bool accepted)
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("top-k-words", isFree: false));
        (_, IUserContext caller) = await SignedInAsync(db, role, plan);

        Result<Guid> result = await HandleAsync(db, caller, problem.Id);

        result.IsSuccess.ShouldBe(accepted);
        if (!accepted)
        {
            result.Error.Code.ShouldBe("Problems.NotFound");   // not 403: a Pro problem isn't leaked (EP-02)
        }
    }

    [Fact]
    public async Task Handle_Should_ReturnTooManyInFlight_When_TwoSubmitsAreStillGrading()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("sum-of-evens"));
        (_, IUserContext caller) = await SignedInAsync(db);

        (await HandleAsync(db, caller, problem.Id)).IsSuccess.ShouldBeTrue();
        Submission running = await db.Submissions.SingleAsync();
        running.MarkRunning();
        await db.SaveChangesAsync();
        (await HandleAsync(db, caller, problem.Id)).IsSuccess.ShouldBeTrue();

        Result<Guid> third = await HandleAsync(db, caller, problem.Id);

        third.IsFailure.ShouldBeTrue();
        third.Error.Code.ShouldBe("Submissions.TooManyInFlight");
        third.Error.Type.ShouldBe(ErrorType.Conflict);
        (await db.Submissions.CountAsync()).ShouldBe(2);
        (await db.OutboxMessages.CountAsync()).ShouldBe(2);
    }

    [Fact]
    public async Task Handle_Should_NotCountFinishedSubmitsRunsOrOtherUsers_When_CheckingInFlight()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("sum-of-evens"));
        (User user, IUserContext caller) = await SignedInAsync(db);
        (User other, _) = await SignedInAsync(db);

        var graded = Submission.Create(user.Id, problem.Id, 1, SubmissionKind.Submit, Code, Now);
        graded.MarkGraded(Verdict.WrongAnswer, null, Now);
        var failed = Submission.Create(user.Id, problem.Id, 1, SubmissionKind.Submit, Code, Now);
        failed.MarkFailed(Now);
        db.Submissions.AddRange(
            graded,
            failed,
            Submission.Create(user.Id, problem.Id, 1, SubmissionKind.Run, Code, Now),
            Submission.Create(user.Id, problem.Id, 1, SubmissionKind.Run, Code, Now),
            Submission.Create(other.Id, problem.Id, 1, SubmissionKind.Submit, Code, Now),
            Submission.Create(other.Id, problem.Id, 1, SubmissionKind.Submit, Code, Now));
        await db.SaveChangesAsync();

        (await HandleAsync(db, caller, problem.Id)).IsSuccess.ShouldBeTrue();
        (await HandleAsync(db, caller, problem.Id)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Handle_Should_ReturnNotProvisioned_When_LocalAccountIsMissing()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("sum-of-evens"));

        Result<Guid> result = await HandleAsync(db, Unprovisioned(), problem.Id);

        result.Error.Code.ShouldBe("Users.NotProvisioned");
    }
}
