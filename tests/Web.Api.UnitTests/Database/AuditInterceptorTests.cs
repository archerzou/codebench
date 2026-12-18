using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Web.Api.Authentication;
using Web.Api.Common;
using Web.Api.Database;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Users;
using static Web.Api.UnitTests.Problems.ProblemTestData;

namespace Web.Api.UnitTests.Database;

/// <summary>3A.6: Problem / TestCase changes and role changes get an audit row in the same save, with the acting user.</summary>
public sealed class AuditInterceptorTests
{
    private static readonly Guid ActorId = Guid.NewGuid();

    private static ApplicationDbContext CreateDbContext(Guid? actor)
    {
        IUserContext userContext = Substitute.For<IUserContext>();
        userContext.TryGetUserId(out Arg.Any<Guid>()).Returns(call =>
        {
            call[0] = actor ?? Guid.Empty;
            return actor is not null;
        });
        IDateTimeProvider clock = Substitute.For<IDateTimeProvider>();
        clock.UtcNow.Returns(Now);

        DbContextOptions<ApplicationDbContext> options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"audit-{Guid.NewGuid()}")
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .AddInterceptors(new AuditInterceptor(userContext, clock))
            .Options;
        return new ApplicationDbContext(options, Substitute.For<IDomainEventsDispatcher>());
    }

    private static JsonElement Json(string? json) => JsonElement.Parse(json.ShouldNotBeNull());

    [Fact]
    public async Task SaveChanges_Should_AuditCreateUpdateAndDeleteWithTheActor_When_ProblemsAndTestsChange()
    {
        using ApplicationDbContext db = CreateDbContext(ActorId);
        Problem problem = await AddAsync(db, Content("audited"), ProblemStatus.Draft, Test("Example"));

        problem.Update(Content("audited", title: "Renamed")).IsSuccess.ShouldBeTrue();
        await db.SaveChangesAsync();
        db.TestCases.Remove(await db.TestCases.SingleAsync());
        await db.SaveChangesAsync();

        List<AuditLog> rows = await db.AuditLogs.OrderBy(a => a.At).ThenBy(a => a.Id).ToListAsync();
        rows.Select(a => (a.Action, a.EntityType)).ShouldBe(
            [(AuditLog.Created, "Problem"), (AuditLog.Created, "TestCase"), (AuditLog.Updated, "Problem"), (AuditLog.Deleted, "TestCase")], ignoreOrder: true);
        rows.ShouldAllBe(a => a.ActorUserId == ActorId && a.At == Now);

        AuditLog update = rows.Single(a => a.Action == AuditLog.Updated);
        update.EntityId.ShouldBe(problem.Id);
        // Keys are the entity's property names; only what changed is in an update.
        Json(update.BeforeJson).GetProperty("Title").GetString().ShouldBe("Title audited");
        Json(update.AfterJson).GetProperty("Title").GetString().ShouldBe("Renamed");
        Json(update.AfterJson).TryGetProperty("Slug", out _).ShouldBeFalse();
        Json(rows.Single(a => a is { Action: AuditLog.Created, EntityType: "Problem" }).AfterJson).GetProperty("Status").GetString().ShouldBe("Draft");
    }

    [Fact]
    public async Task SaveChanges_Should_AuditALimitsOnlyEdit_When_OnlyTheOwnedLimitsChange()
    {
        // PR #63 review: EF replaces the owned Limits value; the change must still be a Problem row with both values.
        using ApplicationDbContext db = CreateDbContext(ActorId);
        Problem problem = await AddAsync(db, Content("limited"), ProblemStatus.Draft);
        Json((await db.AuditLogs.SingleAsync()).AfterJson).GetProperty("Limits").GetProperty("timeoutSeconds").GetInt32().ShouldBe(10);

        problem.Update(Content("limited") with { Limits = new ProblemLimits(5, 256) }).IsSuccess.ShouldBeTrue();
        await db.SaveChangesAsync();
        problem.Update(Content("limited") with { Limits = new ProblemLimits(5, 256) }).IsSuccess.ShouldBeTrue();   // same values again
        await db.SaveChangesAsync();

        AuditLog update = (await db.AuditLogs.Where(a => a.Action == AuditLog.Updated).ToListAsync()).ShouldHaveSingleItem();
        Json(update.BeforeJson).GetProperty("Limits").GetProperty("timeoutSeconds").GetInt32().ShouldBe(10);
        Json(update.AfterJson).GetProperty("Limits").GetProperty("timeoutSeconds").GetInt32().ShouldBe(5);
    }

    [Fact]
    public async Task SaveChanges_Should_AuditARoleChangeButNotOtherUserEdits_When_UsersChange()
    {
        using ApplicationDbContext db = CreateDbContext(actor: null);   // system work: no actor
        var user = User.Create("user_x", "x@example.com", Role.Learner, Now);
        db.Users.Add(user);
        await db.SaveChangesAsync();

        user.ChangeEmail("new@example.com");
        await db.SaveChangesAsync();
        user.ChangeRole(Role.Author);
        await db.SaveChangesAsync();

        AuditLog row = (await db.AuditLogs.ToListAsync()).ShouldHaveSingleItem();   // the create and the email edit aren't audited
        (row.Action, row.EntityType, row.EntityId, row.ActorUserId).ShouldBe((AuditLog.Updated, "User", user.Id, (Guid?)null));
        Json(row.BeforeJson).GetProperty("Role").GetString().ShouldBe("Learner");
        Json(row.AfterJson).GetProperty("Role").GetString().ShouldBe("Author");
    }
}
