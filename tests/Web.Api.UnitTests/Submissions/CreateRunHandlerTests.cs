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

/// <summary>2.2.1 / 2.2.3: a Run grades the visible tests only; anonymous for free problems, sign-in for the rest.</summary>
public sealed class CreateRunHandlerTests : BaseHandlerTest
{
    private const string Code = "public class Solution { }";

    private static Task<Result<Guid>> HandleAsync(ApplicationDbContext db, IUserContext user, Guid problemId) =>
        new CreateRun.Handler(db, user, new PermissionProvider(db, CreateCache()), Clock())
            .Handle(new CreateRun.Command(problemId, Code), CancellationToken.None);

    private static GradeRequested Payload(OutboxMessage message) =>
        JsonSerializer.Deserialize<GradeRequested>(message.Payload, JsonSerializerOptions.Web)!;

    [Fact]
    public async Task Handle_Should_QueueAnUnownedVisibleOnlyRun_When_AnonymousCallerRunsAFreeProblem()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("sum-of-evens"));

        Result<Guid> result = await HandleAsync(db, Anonymous(), problem.Id);

        result.IsSuccess.ShouldBeTrue();
        Submission run = await db.Submissions.SingleAsync();
        run.Id.ShouldBe(result.Value);
        run.UserId.ShouldBeNull();
        run.Kind.ShouldBe(SubmissionKind.Run);

        OutboxMessage message = await db.OutboxMessages.SingleAsync();
        message.Type.ShouldBe(Subjects.RunsCreated);
        GradeRequested request = Payload(message);
        request.SubmissionId.ShouldBe(run.Id);
        request.IncludeHidden.ShouldBeFalse();   // visible tests only
        request.ProblemVersion.ShouldBe(1);
    }

    [Fact]
    public async Task Handle_Should_OwnTheRun_When_CallerIsSignedIn()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("sum-of-evens"));
        (User user, IUserContext caller) = await SignedInAsync(db);

        Result<Guid> result = await HandleAsync(db, caller, problem.Id);

        (await db.Submissions.SingleAsync(s => s.Id == result.Value)).UserId.ShouldBe(user.Id);
    }

    [Fact]
    public async Task Handle_Should_ReturnSignInRequired_When_AnonymousCallerRunsAProProblem()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("top-k-words", isFree: false));

        Result<Guid> result = await HandleAsync(db, Anonymous(), problem.Id);

        result.Error.Code.ShouldBe("Submissions.SignInRequired");
        result.Error.Type.ShouldBe(ErrorType.Unauthorized);
        (await db.OutboxMessages.AnyAsync()).ShouldBeFalse();
    }

    [Theory]
    [InlineData(Plan.Free, false)]
    [InlineData(Plan.Pro, true)]
    public async Task Handle_Should_OnlyRunProProblems_When_CallerCanOpenThem(Plan plan, bool accepted)
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("top-k-words", isFree: false));
        (_, IUserContext caller) = await SignedInAsync(db, Role.Learner, plan);

        Result<Guid> result = await HandleAsync(db, caller, problem.Id);

        result.IsSuccess.ShouldBe(accepted);
        if (!accepted)
        {
            result.Error.Code.ShouldBe("Problems.NotFound");   // a Pro problem isn't leaked to a free user (EP-02)
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_Should_RejectBeforeQueueing_When_SignedInUserIsDisabled(bool isFree)
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("some-problem", isFree: isFree));
        (_, IUserContext caller) = await SignedInAsync(db, Role.Learner, Plan.Pro, disabled: true);

        Result<Guid> result = await HandleAsync(db, caller, problem.Id);

        result.Error.Code.ShouldBe("Submissions.NotAllowed");
        result.Error.Type.ShouldBe(ErrorType.Forbidden);
        (await db.Submissions.AnyAsync()).ShouldBeFalse();
        (await db.OutboxMessages.AnyAsync()).ShouldBeFalse();
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_ProblemIsADraft()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("draft-one"), ProblemStatus.Draft);

        Result<Guid> result = await HandleAsync(db, Anonymous(), problem.Id);

        result.Error.Code.ShouldBe("Problems.NotFound");
    }

    [Fact]
    public async Task Handle_Should_ReturnNotProvisioned_When_SignedInWithoutLocalAccount()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem problem = await AddAsync(db, Content("sum-of-evens"));

        Result<Guid> result = await HandleAsync(db, Unprovisioned(), problem.Id);

        result.Error.Code.ShouldBe("Users.NotProvisioned");
    }
}
