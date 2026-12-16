using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Web.Api.Database;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class DeleteProblemTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task DeleteProblem_Should_RemoveTheDraftAndItsTests_When_Admin()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug()), Test("Example"), Test("Secret", hidden: true)));
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.DeleteAsync($"admin/problems/{draft.Id}");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await WithDbAsync(db => db.Problems.AnyAsync(p => p.Id == draft.Id))).ShouldBeFalse();
        (await WithDbAsync(db => db.TestCases.AnyAsync(t => t.ProblemId == draft.Id))).ShouldBeFalse();   // FK cascade
    }

    [Fact]
    public async Task DeleteProblem_Should_Return409NotA500_When_TheDraftIsSavedBeforeTheDelete()
    {
        // PR #61 review: the DELETE checks xmin; a save landing between load and delete → 409 VersionMismatch, draft kept.
        // Deterministic: the test updates the row (uncommitted), the DELETE loads the old version and then waits on it.
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Admin);

        using IServiceScope scope = Factory.Services.CreateScope();
        ApplicationDbContext holder = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Task<HttpResponseMessage> delete;
        await using (IDbContextTransaction held = await holder.Database.BeginTransactionAsync())
        {
            await holder.Database.ExecuteSqlAsync($"UPDATE problems SET title = 'Saved meanwhile' WHERE id = {draft.Id}");

            delete = HttpClient.DeleteAsync($"admin/problems/{draft.Id}");
            await WaitForLockWaitersAsync(Factory.Services, expected: 1);

            await held.CommitAsync();
        }

        using HttpResponseMessage response = await delete;
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.VersionMismatch");
        (await WithDbAsync(db => db.Problems.AnyAsync(p => p.Id == draft.Id))).ShouldBeTrue();
    }

    [Fact]
    public async Task DeleteProblem_Should_Return409_When_Published()
    {
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug())));
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.DeleteAsync($"admin/problems/{live.Id}");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.CannotDelete");
    }

    [Fact]
    public async Task DeleteProblem_Should_Return403_When_AuthorLacksProblemsDelete()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Author);

        (await HttpClient.DeleteAsync($"admin/problems/{draft.Id}")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await WithDbAsync(db => db.Problems.AnyAsync(p => p.Id == draft.Id))).ShouldBeTrue();
    }
}
