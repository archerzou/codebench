using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static IntegrationTests.Admin.AdminProblemsApi;

namespace IntegrationTests.Admin;

/// <summary>3A.2.2 / DM-07 (If-Match on xmin) and 3A.2.3 / DM-08 (a Published problem is edited through a draft copy).</summary>
public sealed class UpdateProblemTests(IntegrationTestWebAppFactory factory) : BaseIntegrationTest(factory)
{
    [Fact]
    public async Task UpdateProblem_Should_SaveAndRotateTheETag_When_DraftAndIfMatchIsCurrent()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Author);
        string etag = await ETagAsync(HttpClient, draft.Id);

        using HttpResponseMessage response = await PutAsync(HttpClient, draft.Id, Content(draft.Slug, "Renamed title"), etag);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        UpdateProblem.Response? saved = await response.Content.ReadFromJsonAsync<UpdateProblem.Response>(TestJson.Options);
        saved.ShouldNotBeNull().Id.ShouldBe(draft.Id);
        saved.ETag.ShouldNotBe(etag);
        response.Headers.ETag.ShouldNotBeNull().Tag.ShouldBe(saved.ETag);
        (await WithDbAsync(db => db.Problems.AsNoTracking().SingleAsync(p => p.Id == draft.Id))).Title.ShouldBe("Renamed title");
    }

    [Fact]
    public async Task UpdateProblem_Should_Return409_When_IfMatchIsStale()
    {
        // Two editors load the same version; the second save must not silently overwrite the first.
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Author);
        string loaded = await ETagAsync(HttpClient, draft.Id);
        (await PutAsync(HttpClient, draft.Id, Content(draft.Slug, "First editor"), loaded)).StatusCode.ShouldBe(HttpStatusCode.OK);

        HttpResponseMessage second = await PutAsync(HttpClient, draft.Id, Content(draft.Slug, "Second editor"), loaded);

        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await second.Content.ReadAsStringAsync()).ShouldContain("Problems.VersionMismatch");
        (await WithDbAsync(db => db.Problems.AsNoTracking().SingleAsync(p => p.Id == draft.Id))).Title.ShouldBe("First editor");
    }

    [Fact]
    public async Task UpdateProblem_Should_LetOnlyOneOfTwoRacingSavesWin_When_BothPassTheLoadCheck()
    {
        // Deterministic race (DM-07): both requests load the same xmin and pass the If-Match check while the row is
        // locked, then their UPDATEs run one after the other. The token makes the second `WHERE xmin = …` match no
        // row → 409. Without the token at save time both would return 200 and the first edit would be lost.
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Author);
        string etag = await ETagAsync(HttpClient, draft.Id);

        using IServiceScope scope = Factory.Services.CreateScope();
        ApplicationDbContext holder = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Task<HttpResponseMessage> first;
        Task<HttpResponseMessage> second;
        await using (IDbContextTransaction held = await holder.Database.BeginTransactionAsync())
        {
            await holder.Database.ExecuteSqlAsync($"SELECT id FROM problems WHERE id = {draft.Id} FOR UPDATE");

            first = PutAsync(HttpClient, draft.Id, Content(draft.Slug, "Editor A"), etag);
            second = PutAsync(HttpClient, draft.Id, Content(draft.Slug, "Editor B"), etag);
            await WaitForBlockedUpdatesAsync(expected: 2);

            await held.RollbackAsync();
        }

        using HttpResponseMessage a = await first;
        using HttpResponseMessage b = await second;
        new[] { a.StatusCode, b.StatusCode }.Order().ShouldBe([HttpStatusCode.OK, HttpStatusCode.Conflict]);
        HttpResponseMessage loser = a.StatusCode == HttpStatusCode.Conflict ? a : b;
        (await loser.Content.ReadAsStringAsync()).ShouldContain("Problems.VersionMismatch");
    }

    [Fact]
    public async Task UpdateProblem_Should_Return400_When_IfMatchIsMissing()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await PutAsync(HttpClient, draft.Id, Content(draft.Slug), ifMatch: null);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("If-Match");
    }

    [Fact]
    public async Task UpdateProblem_Should_EditADraftCopyAndLeaveTheLiveVersion_When_Published()
    {
        // DM-08: learners keep the published content and tests until the copy is published (3A.4).
        string slug = UniqueSlug();
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(slug, "Live title"), Test("Example"), Test("Secret", hidden: true)));
        await SignInAsync(Role.Author);

        using HttpResponseMessage response = await PutAsync(HttpClient, live.Id, Content(slug, "Revised title"), await ETagAsync(HttpClient, live.Id));

        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        UpdateProblem.Response copy = (await response.Content.ReadFromJsonAsync<UpdateProblem.Response>(TestJson.Options)).ShouldNotBeNull();
        copy.Id.ShouldNotBe(live.Id);
        copy.DraftOfProblemId.ShouldBe(live.Id);

        GetProblemForEdit.Response? draft = await HttpClient.GetFromJsonAsync<GetProblemForEdit.Response>($"admin/problems/{copy.Id}", TestJson.Options);
        draft.ShouldNotBeNull();
        (draft.Status, draft.Title, draft.Slug).ShouldBe((ProblemStatus.Draft, "Revised title", slug));
        draft.Tests.Select(t => (t.Name, t.IsHidden)).ShouldBe([("Example", false), ("Secret", true)]);
        (await HttpClient.GetStringAsync($"problems/{slug}")).ShouldContain("Live title");

        // The editor continues on the copy; a second "edit the live version" finds it.
        (await PutAsync(HttpClient, copy.Id, Content(slug, "Revised again"), copy.ETag)).StatusCode.ShouldBe(HttpStatusCode.OK);
        HttpResponseMessage again = await PutAsync(HttpClient, live.Id, Content(slug), await ETagAsync(HttpClient, live.Id));
        again.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await again.Content.ReadAsStringAsync()).ShouldContain("Problems.DraftExists");
    }

    [Fact]
    public async Task UpdateProblem_Should_Return400_When_PublishedSlugWouldChange()
    {
        Problem live = await WithDbAsync(db => AddAsync(db, ProblemStatus.Published, Content(UniqueSlug())));
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await PutAsync(HttpClient, live.Id, Content(UniqueSlug()), await ETagAsync(HttpClient, live.Id));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.SlugLocked");
    }

    [Fact]
    public async Task UpdateProblem_Should_Return409_When_Archived()
    {
        Problem archived = await WithDbAsync(db => AddAsync(db, ProblemStatus.Archived, Content(UniqueSlug())));
        await SignInAsync(Role.Author);

        HttpResponseMessage response = await PutAsync(HttpClient, archived.Id, Content(archived.Slug), await ETagAsync(HttpClient, archived.Id));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Problems.NotEditable");
    }

    [Fact]
    public async Task UpdateProblem_Should_Return403_When_Learner()
    {
        Problem draft = await WithDbAsync(db => AddAsync(db, ProblemStatus.Draft, Content(UniqueSlug())));
        await SignInAsync(Role.Learner);

        (await PutAsync(HttpClient, draft.Id, Content(draft.Slug), "\"1\"")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    /// <summary>
    /// Waits until <paramref name="expected"/> sessions are blocked on a row lock (the held FOR UPDATE). Polls from its own
    /// connection, outside the holder's transaction: inside a transaction Postgres serves <c>pg_stat_activity</c> from
    /// the snapshot of its first read, so the count would never change.
    /// </summary>
    private async Task WaitForBlockedUpdatesAsync(int expected)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            int blocked = await WithDbAsync(db => db.Database.SqlQuery<int>(
                $"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE wait_event_type = 'Lock'").SingleAsync());
            if (blocked >= expected)
            {
                return;
            }

            DateTime.UtcNow.ShouldBeLessThan(deadline, $"only {blocked} of {expected} updates reached the row lock");
            await Task.Delay(50);
        }
    }
}
