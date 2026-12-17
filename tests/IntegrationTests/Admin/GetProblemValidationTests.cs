using System.Net;
using System.Net.Http.Json;
using CodeBench.Contracts;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class GetProblemValidationTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task GetProblemValidation_Should_ShowTheRunAndWhetherItIsStillCurrent_When_Validated()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Example"), Test("Secret", hidden: true)));
        await SignInAsync(Role.Author);
        Guid validationId = await ValidateAsync(HttpClient, draft.Id);

        GetProblemValidation.Response pending = await GetAsync(draft.Id);
        (pending.Id, pending.Status, pending.IsCurrent).ShouldBe((validationId, ProblemValidationStatus.Pending, true));

        await CompleteValidationAsync(Factory.Services, validationId, Verdicts.Accepted, "Example", "Secret");
        GetProblemValidation.Response passed = await GetAsync(draft.Id);
        passed.Status.ShouldBe(ProblemValidationStatus.Passed);
        passed.Tests.Select(t => (t.Name, t.Hidden, t.Passed, t.ElapsedMicros)).ShouldBe([("Example", false, true, 120L), ("Secret", true, true, 120L)]);

        // A test edit after the run: the run no longer describes the draft.
        (await HttpClient.PostAsJsonAsync($"admin/problems/{draft.Id}/tests", Test("Another"), TestJson.Options)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await GetAsync(draft.Id)).IsCurrent.ShouldBeFalse();
    }

    [Fact]
    public async Task GetProblemValidation_Should_Return404_When_NeverValidated()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Example")));
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await HttpClient.GetAsync($"admin/problems/{draft.Id}/validation");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.NoValidation");
    }

    private async Task<GetProblemValidation.Response> GetAsync(Guid problemId) =>
        (await HttpClient.GetFromJsonAsync<GetProblemValidation.Response>($"admin/problems/{problemId}/validation", TestJson.Options)).ShouldNotBeNull();
}
