using System.Reflection;
using Web.Api.Authentication;
using Web.Api.Authorization;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;
using static Web.Api.UnitTests.Submissions.SubmissionTestData;

namespace Web.Api.UnitTests.Submissions;

/// <summary>2.2.5: owner only (foreign id → 404, EP-07); anonymous Runs by id; hidden results redacted (QY-04).</summary>
public sealed class GetSubmissionHandlerTests : BaseHandlerTest
{
    private const string SecretMessage = "expected 42 but got 41 for [7,7,7]";

    private static Task<Result<GetSubmission.Response>> HandleAsync(ApplicationDbContext db, IUserContext user, Guid id) =>
        new GetSubmission.Handler(db, user, new PermissionProvider(db, CreateCache()))
            .Handle(new GetSubmission.Query(id), CancellationToken.None);

    private static async Task<Submission> AddSubmissionAsync(ApplicationDbContext db, Guid? userId, SubmissionKind kind = SubmissionKind.Submit)
    {
        Problem problem = await AddAsync(db, Content($"p-{Guid.NewGuid():N}"[..20]), ProblemStatus.Published,
            Test("Example"), Test("Empty"), Test("Secret", hidden: true));
        var submission = Submission.Create(userId, problem.Id, 1, kind, "code", Now);
        submission.MarkGraded(Verdict.WrongAnswer, "warning CS0168", Now.AddSeconds(2));
        db.Submissions.Add(submission);
        db.SubmissionTestResults.AddRange(
            SubmissionTestResult.Create(submission.Id, new SubmissionTestResultContent
            {
                TestName = "Secret",
                IsHidden = true,
                Passed = false,
                ElapsedMicros = 9,
                AllocatedBytes = 64,
                Message = SecretMessage,
                DetailsJson = """{"args":[7,7,7]}"""
            }),
            SubmissionTestResult.Create(submission.Id, new SubmissionTestResultContent
            {
                TestName = "Empty",
                Passed = false,
                ElapsedMicros = 2,
                Message = "expected 0 but got 1",
                DetailsJson = """{"got":1}"""
            }),
            SubmissionTestResult.Create(submission.Id, new SubmissionTestResultContent { TestName = "Example", Passed = true, ElapsedMicros = 3 }));
        await db.SaveChangesAsync();
        return submission;
    }

    [Fact]
    public async Task Handle_Should_ReturnResultsInProblemOrder_When_OwnerAsks()
    {
        using ApplicationDbContext db = CreateDbContext();
        (User user, IUserContext caller) = await SignedInAsync(db);
        Submission submission = await AddSubmissionAsync(db, user.Id);

        Result<GetSubmission.Response> result = await HandleAsync(db, caller, submission.Id);

        result.IsSuccess.ShouldBeTrue();
        GetSubmission.Response response = result.Value;
        response.Status.ShouldBe(SubmissionStatus.Graded);
        response.Verdict.ShouldBe(Verdict.WrongAnswer);
        response.CompilerOutput.ShouldBe("warning CS0168");
        response.Tests.Select(t => t.Name).ShouldBe(["Example", "Empty", "Secret"]);
        GetSubmission.Response.TestResult visible = response.Tests[1];
        visible.Message.ShouldBe("expected 0 but got 1");
        visible.Details!.Value.GetProperty("got").GetInt32().ShouldBe(1);
    }

    [Fact]
    public async Task Handle_Should_RedactHiddenResults_When_Returned()
    {
        using ApplicationDbContext db = CreateDbContext();
        (User user, IUserContext caller) = await SignedInAsync(db);
        Submission submission = await AddSubmissionAsync(db, user.Id);

        GetSubmission.Response response = (await HandleAsync(db, caller, submission.Id)).Value;

        GetSubmission.Response.TestResult hidden = response.Tests.Single(t => t.Hidden);
        hidden.Name.ShouldBe("Secret");
        hidden.Passed.ShouldBeFalse();
        hidden.ElapsedMicros.ShouldBe(9);
        hidden.AllocatedBytes.ShouldBe(64);
        hidden.Message.ShouldBe(GetSubmission.HiddenTestFailedMessage);
        hidden.Details.ShouldBeNull();
    }

    [Fact]
    public void Response_Should_HaveNoFieldForCodeArgsOrExpectedValues_When_Inspected()
    {
        string[] names = [.. new[] { typeof(GetSubmission.Response), typeof(GetSubmission.Response.TestResult) }
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Select(p => p.Name)];

        names.ShouldNotContain(n => n.Contains("Args", StringComparison.Ordinal) ||
                                    n.Contains("Expected", StringComparison.Ordinal) ||
                                    n.Contains("Reference", StringComparison.Ordinal) ||
                                    n == "Code");
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_SubmissionBelongsToSomeoneElse()
    {
        using ApplicationDbContext db = CreateDbContext();
        (User owner, _) = await SignedInAsync(db);
        (_, IUserContext stranger) = await SignedInAsync(db);
        Submission submission = await AddSubmissionAsync(db, owner.Id);

        Result<GetSubmission.Response> result = await HandleAsync(db, stranger, submission.Id);

        result.Error.Code.ShouldBe("Submissions.NotFound");   // 404, not 403 (EP-07)
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_AnonymousCallerAsksForAnOwnedSubmission()
    {
        using ApplicationDbContext db = CreateDbContext();
        (User owner, _) = await SignedInAsync(db);
        Submission run = await AddSubmissionAsync(db, owner.Id, SubmissionKind.Run);

        Result<GetSubmission.Response> result = await HandleAsync(db, Anonymous(), run.Id);

        result.Error.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_OwnerIsDisabled()
    {
        using ApplicationDbContext db = CreateDbContext();
        (User owner, IUserContext caller) = await SignedInAsync(db, disabled: true);
        Submission submission = await AddSubmissionAsync(db, owner.Id);

        Result<GetSubmission.Response> result = await HandleAsync(db, caller, submission.Id);

        result.Error.Code.ShouldBe("Submissions.NotFound");
    }

    [Fact]
    public async Task Handle_Should_ReturnTheRun_When_RunIsAnonymous()
    {
        using ApplicationDbContext db = CreateDbContext();
        (_, IUserContext someone) = await SignedInAsync(db);
        Submission run = await AddSubmissionAsync(db, null, SubmissionKind.Run);

        (await HandleAsync(db, Anonymous(), run.Id)).Value.Kind.ShouldBe(SubmissionKind.Run);
        (await HandleAsync(db, someone, run.Id)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_IdIsUnknown()
    {
        using ApplicationDbContext db = CreateDbContext();

        Result<GetSubmission.Response> result = await HandleAsync(db, Anonymous(), Guid.NewGuid());

        result.Error.Code.ShouldBe("Submissions.NotFound");
    }
}
