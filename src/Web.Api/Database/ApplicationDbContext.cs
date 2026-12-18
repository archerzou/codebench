using Microsoft.EntityFrameworkCore;
using Web.Api.Common;
using Web.Api.Features.Admin;
using Web.Api.Features.Problems;
using Web.Api.Features.Progress;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;
using Web.Api.Messaging;

namespace Web.Api.Database;

public sealed class ApplicationDbContext(
    DbContextOptions<ApplicationDbContext> options,
    IDomainEventsDispatcher domainEventsDispatcher)
    : DbContext(options)
{
    public DbSet<User> Users { get; set; }

    public DbSet<RolePermission> RolePermissions { get; set; }

    public DbSet<Problem> Problems { get; set; }

    public DbSet<TestCase> TestCases { get; set; }

    public DbSet<ProblemValidation> ProblemValidations { get; set; }

    public DbSet<Submission> Submissions { get; set; }

    public DbSet<SubmissionTestResult> SubmissionTestResults { get; set; }

    public DbSet<UserProblemProgress> UserProblemProgress { get; set; }

    public DbSet<OutboxMessage> OutboxMessages { get; set; }

    public DbSet<AuditLog> AuditLogs { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);

        modelBuilder.HasDefaultSchema(Schemas.Default);
    }

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        // When should you publish domain events?
        //
        // 1. BEFORE calling SaveChangesAsync
        //     - domain events are part of the same transaction
        //     - immediate consistency
        // 2. AFTER calling SaveChangesAsync
        //     - domain events are a separate transaction
        //     - eventual consistency
        //     - handlers can fail

        List<IDomainEvent> domainEvents = ExtractDomainEvents();
        int result = await base.SaveChangesAsync(cancellationToken);

        await PublishDomainEventsAsync(domainEvents, cancellationToken);

        return result;
    }

    private async Task PublishDomainEventsAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken)
    {
        await domainEventsDispatcher.DispatchAsync(domainEvents, cancellationToken);
    }

    private List<IDomainEvent> ExtractDomainEvents()
    {
        var domainEvents = ChangeTracker
            .Entries<Entity>()
            .Select(entry => entry.Entity)
            .SelectMany(entity =>
            {
                List<IDomainEvent> domainEvents = entity.DomainEvents;

                entity.ClearDomainEvents();

                return domainEvents;
            })
            .ToList();
        return domainEvents;
    }
}
