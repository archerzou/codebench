using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Web.Api.Features.Problems;
using Web.Api.Features.Submissions;
using Web.Api.Features.Users;

namespace Web.Api.Database.Configurations;

internal sealed class SubmissionConfiguration : IEntityTypeConfiguration<Submission>
{
    public void Configure(EntityTypeBuilder<Submission> builder)
    {
        builder.HasKey(s => s.Id);

        // Submissions are history: neither a problem nor a user row may be deleted from under them (users are
        // soft-deleted; only never-published drafts are deleted, and those have no submissions).
        builder.HasOne<Problem>().WithMany().HasForeignKey(s => s.ProblemId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<User>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Restrict);

        builder.Property(s => s.Kind).HasConversion<string>().HasMaxLength(16);
        builder.Property(s => s.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(s => s.Verdict).HasConversion<string>().HasMaxLength(32);
        builder.Property(s => s.Code).HasMaxLength(Submission.MaxCodeLength).IsRequired();
        builder.Property(s => s.CompilerOutput).HasMaxLength(Submission.MaxCompilerOutputLength);

        // Optimistic concurrency over Postgres xmin (as for Problem): two writers finalising the same Pending submission
        // (overlapping result deliveries, or a result racing the stale-submission sweep) — only one save can commit.
        builder.Property<uint>(ProblemConfiguration.RowVersion).HasColumnName("xmin").HasColumnType("xid").IsRowVersion();

        // "My submissions" (GET /me/submissions) and the in-flight cap read a user's newest rows first (DM-03).
        builder.HasIndex(s => new { s.UserId, s.CreatedAt }).IsDescending(false, true);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("ck_submissions_submit_has_user", "kind <> 'Submit' OR user_id IS NOT NULL");
            t.HasCheckConstraint("ck_submissions_verdict_iff_graded", "(status = 'Graded') = (verdict IS NOT NULL)");
            t.HasCheckConstraint("ck_submissions_final_has_time", "(status IN ('Graded', 'Failed')) = (graded_at IS NOT NULL)");
            t.HasCheckConstraint("ck_submissions_problem_version_positive", "problem_version >= 1");
        });
    }
}
