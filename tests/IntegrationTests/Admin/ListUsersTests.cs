using System.Net;
using System.Net.Http.Json;
using Web.Api.Common;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class ListUsersTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task ListUsers_Should_ShowRoleAndLastActivity_When_SearchedByEmail()
    {
        string email = UniqueEmail();
        User learner = await CreateUserAsync(email: email);
        Problem problem = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug()), Test("Example")));
        Submission submit = await WithDbAsync(db => AddGradedSubmitAsync(db, learner.Id, problem.Id, Verdict.Accepted));
        await SignInAsync(Role.Admin);

        PagedList<ListUsers.Response>? page = await HttpClient.GetFromJsonAsync<PagedList<ListUsers.Response>>(
            $"admin/users?q={email.ToUpperInvariant()}", TestJson.Options);

        ListUsers.Response row = page.ShouldNotBeNull().Items.ShouldHaveSingleItem();
        (row.Id, row.Email, row.Role, row.IsDisabled, row.IsDemo).ShouldBe((learner.Id, email, Role.Learner, false, false));
        row.LastActiveAt.ShouldNotBeNull().ShouldBe(submit.CreatedAt, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task ListUsers_Should_FilterByRole_When_Given()
    {
        await SignInAsync(Role.Admin);

        PagedList<ListUsers.Response>? page = await HttpClient.GetFromJsonAsync<PagedList<ListUsers.Response>>("admin/users?role=author&pageSize=100", TestJson.Options);

        page.ShouldNotBeNull().Items.ShouldAllBe(u => u.Role == Role.Author);
        (await HttpClient.GetAsync("admin/users?role=owner")).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ListUsers_Should_Return403_When_AuthorLacksUsersManage()
    {
        await SignInAsync(Role.Author);

        (await HttpClient.GetAsync("admin/users")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
