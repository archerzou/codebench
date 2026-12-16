using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

public sealed class ArchiveProblemTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task ArchiveProblem_Should_HideItFromLearnersDespiteTheCache_When_Admin()
    {
        string slug = UniqueSlug();
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(slug)));
        (await HttpClient.GetAsync($"problems/{slug}")).StatusCode.ShouldBe(HttpStatusCode.OK);   // now cached (problems:{slug})
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.PostAsync($"admin/problems/{live.Id}/archive", content: null);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await HttpClient.GetAsync($"problems/{slug}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);   // QY-05: invalidated
        (await WithDbAsync(db => db.Problems.AsNoTracking().SingleAsync(p => p.Id == live.Id))).Status.ShouldBe(ProblemStatus.Archived);
    }

    [Fact]
    public async Task ArchiveProblem_Should_DeleteItsDraftCopy_When_OneExists()
    {
        string slug = UniqueSlug();
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(slug)));
        await SignInAsync(Role.Admin);
        (await PutAsync(HttpClient, live.Id, Content(slug, "Edited"), await ETagAsync(HttpClient, live.Id))).StatusCode.ShouldBe(HttpStatusCode.OK);

        (await HttpClient.PostAsync($"admin/problems/{live.Id}/archive", content: null)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await WithDbAsync(db => db.Problems.CountAsync(p => p.Slug == slug))).ShouldBe(1);
    }

    [Fact]
    public async Task ArchiveProblem_Should_NeverLeaveADraftCopy_When_AFirstEditRacesTheArchive()
    {
        // PR #61 review: both handlers queue on the same problem lock (the test holds it until both wait), then run one
        // after the other. Edit first → archive deletes its copy; archive first → the edit re-reads Archived → 409.
        // Either way no copy of an archived problem survives.
        string slug = UniqueSlug();
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(slug)));
        await SignInAsync(Role.Admin);
        string etag = await ETagAsync(HttpClient, live.Id);

        using IServiceScope scope = Factory.Services.CreateScope();
        ApplicationDbContext holder = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Task<HttpResponseMessage> edit;
        Task<HttpResponseMessage> archive;
        await using (IDbContextTransaction held = await holder.Database.BeginTransactionAsync())
        {
            await holder.Database.AcquireForTransactionAsync(ProblemLock.Key(live.Id), CancellationToken.None);

            edit = PutAsync(HttpClient, live.Id, Content(slug, "Edited"), etag);
            archive = HttpClient.PostAsync($"admin/problems/{live.Id}/archive", content: null);
            await WaitForLockWaitersAsync(Factory.Services, expected: 2);   // both took the lock path

            await held.RollbackAsync();
        }

        using HttpResponseMessage edited = await edit;
        using HttpResponseMessage archived = await archive;
        archived.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        edited.StatusCode.ShouldBeOneOf(HttpStatusCode.OK, HttpStatusCode.Conflict);
        (await WithDbAsync(db => db.Problems.CountAsync(p => p.DraftOfProblemId == live.Id))).ShouldBe(0);
        (await WithDbAsync(db => db.Problems.AsNoTracking().SingleAsync(p => p.Id == live.Id))).Status.ShouldBe(ProblemStatus.Archived);
    }

    [Fact]
    public async Task ArchiveProblem_Should_Return409AndKeepItLive_When_TheDraftCopyChangesBeforeTheDelete()
    {
        // PR #61 review: the copy's DELETE checks xmin. A save that lands while the archive waits → 409, not a 500, and the
        // archive rolls back (deterministic: the test updates the copy row and holds it until the archive's DELETE waits).
        string slug = UniqueSlug();
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(slug)));
        await SignInAsync(Role.Admin);
        (await PutAsync(HttpClient, live.Id, Content(slug, "Edited"), await ETagAsync(HttpClient, live.Id))).StatusCode.ShouldBe(HttpStatusCode.OK);
        Guid copyId = await WithDbAsync(db => db.Problems.Where(p => p.DraftOfProblemId == live.Id).Select(p => p.Id).SingleAsync());

        using IServiceScope scope = Factory.Services.CreateScope();
        ApplicationDbContext holder = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Task<HttpResponseMessage> archive;
        await using (IDbContextTransaction held = await holder.Database.BeginTransactionAsync())
        {
            await holder.Database.ExecuteSqlAsync($"UPDATE problems SET title = 'Saved meanwhile' WHERE id = {copyId}");

            archive = HttpClient.PostAsync($"admin/problems/{live.Id}/archive", content: null);
            await WaitForLockWaitersAsync(Factory.Services, expected: 1);   // the archive's DELETE waits on the copy row

            await held.CommitAsync();
        }

        using HttpResponseMessage response = await archive;
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.VersionMismatch");
        (await WithDbAsync(db => db.Problems.AsNoTracking().SingleAsync(p => p.Id == live.Id))).Status.ShouldBe(ProblemStatus.Published);
        (await WithDbAsync(db => db.Problems.AnyAsync(p => p.Id == copyId))).ShouldBeTrue();
    }

    [Fact]
    public async Task ArchiveProblem_Should_Return409_When_Draft()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Admin);

        HttpResponseMessage response = await HttpClient.PostAsync($"admin/problems/{draft.Id}/archive", content: null);

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.CannotArchiveDraft");
    }

    [Fact]
    public async Task ArchiveProblem_Should_Return403_When_AuthorLacksProblemsPublish()
    {
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug())));
        await SignInAsync(Role.Author);

        (await HttpClient.PostAsync($"admin/problems/{live.Id}/archive", content: null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
