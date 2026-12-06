using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Web.Api.Database;

namespace Web.Api.UnitTests.Abstractions;

public abstract class BaseHandlerTest
{
    protected static ApplicationDbContext CreateDbContext(IDomainEventsDispatcher? domainEventsDispatcher = null)
    {
        DbContextOptions<ApplicationDbContext> options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"vertical-slice-{Guid.NewGuid()}")
            // Handlers may open a transaction (e.g. CreateSubmission's per-user lock). InMemory has none and no concurrent
            // writers; locking and atomicity are covered by the Postgres integration tests instead.
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        return new ApplicationDbContext(options, domainEventsDispatcher ?? Substitute.For<IDomainEventsDispatcher>());
    }

    protected static HybridCache CreateCache()
    {
        var services = new ServiceCollection();
#pragma warning disable EXTEXP0018 // HybridCache is released; the API is stable in .NET 10 (same as the API's registration).
        services.AddHybridCache();
#pragma warning restore EXTEXP0018
        return services.BuildServiceProvider().GetRequiredService<HybridCache>();
    }
}
