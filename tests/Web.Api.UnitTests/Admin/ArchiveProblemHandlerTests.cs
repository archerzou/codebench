using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.UnitTests.Abstractions;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Admin;

public sealed class ArchiveProblemHandlerTests : BaseHandlerTest
{
    private static Task<Result> HandleAsync(ApplicationDbContext db, Guid id, HybridCache? cache = null) =>
        new ArchiveProblem.Handler(db, cache ?? CreateCache()).Handle(new ArchiveProblem.Command(id), CancellationToken.None);

    [Fact]
    public async Task Handle_Should_ArchiveAndClearTheCatalogCache_When_Published()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem live = await AddAsync(db, Content("live"), ProblemStatus.Published);
        HybridCache cache = CreateCache();
        string key = ProblemCacheKeys.BySlug("live");
        await cache.SetAsync(key, "cached detail", tags: ProblemCacheKeys.Tags);

        (await HandleAsync(db, live.Id, cache)).IsSuccess.ShouldBeTrue();

        (await db.Problems.AsNoTracking().SingleAsync()).Status.ShouldBe(ProblemStatus.Archived);
        string? after = await cache.GetOrCreateAsync<string?>(key, _ => ValueTask.FromResult<string?>(null));
        after.ShouldBeNull();   // QY-05: Archive invalidates problems:*
    }

    [Fact]
    public async Task Handle_Should_DeleteTheDraftCopy_When_ArchivingItsOriginal()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem live = await AddAsync(db, Content("live"), ProblemStatus.Published);
        db.Problems.Add(live.CreateDraftCopy(Content("live"), Now).Value);
        await db.SaveChangesAsync();

        (await HandleAsync(db, live.Id)).IsSuccess.ShouldBeTrue();

        (await db.Problems.AsNoTracking().SingleAsync()).Id.ShouldBe(live.Id);
    }

    [Fact]
    public async Task Handle_Should_ReturnConflict_When_Draft()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem draft = await AddAsync(db, Content("draft"), ProblemStatus.Draft);

        (await HandleAsync(db, draft.Id)).Error.Code.ShouldBe("Problems.CannotArchiveDraft");
    }

    [Fact]
    public async Task Handle_Should_BeIdempotent_When_AlreadyArchived()
    {
        using ApplicationDbContext db = CreateDbContext();
        Problem archived = await AddAsync(db, Content("gone"), ProblemStatus.Archived);

        (await HandleAsync(db, archived.Id)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Handle_Should_ReturnNotFound_When_IdIsUnknown()
    {
        using ApplicationDbContext db = CreateDbContext();

        (await HandleAsync(db, Guid.NewGuid())).Error.Type.ShouldBe(ErrorType.NotFound);
    }
}
