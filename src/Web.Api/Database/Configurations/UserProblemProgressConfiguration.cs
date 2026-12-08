using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Web.Api.Features.Problems;
using Web.Api.Features.Progress;
using Web.Api.Features.Users;

namespace Web.Api.Database.Configurations;

internal sealed class UserProblemProgressConfiguration : IEntityTypeConfiguration<UserProblemProgress>
{
    public void Configure(EntityTypeBuilder<UserProblemProgress> builder)
    {
        builder.ToTable("user_problem_progress");
        builder.HasKey(p => new { p.UserId, p.ProblemId });

        builder.HasOne<User>().WithMany().HasForeignKey(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Problem>().WithMany().HasForeignKey(p => p.ProblemId).OnDelete(DeleteBehavior.Restrict);

        builder.Property(p => p.BestVerdict).HasConversion<string>().HasMaxLength(32);

        // Optimistic concurrency over xmin: two results for the same user + problem both read Attempts = n; without a
        // token the second save would write n + 1 over the first and lose an attempt. Now it fails and is redelivered.
        builder.Property<uint>(ProblemConfiguration.RowVersion).HasColumnName("xmin").HasColumnType("xid").IsRowVersion();

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("ck_user_problem_progress_attempts_positive", "attempts >= 1");
            t.HasCheckConstraint("ck_user_problem_progress_solved_means_accepted", "solved_at IS NULL OR best_verdict = 'Accepted'");
        });
    }
}
