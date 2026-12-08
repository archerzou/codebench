using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Web.Api.Features.Submissions;

namespace Web.Api.Database.Configurations;

internal sealed class SubmissionTestResultConfiguration : IEntityTypeConfiguration<SubmissionTestResult>
{
    public void Configure(EntityTypeBuilder<SubmissionTestResult> builder)
    {
        builder.HasKey(r => new { r.SubmissionId, r.TestName });   // test names are unique per problem

        builder.HasOne<Submission>().WithMany().HasForeignKey(r => r.SubmissionId).OnDelete(DeleteBehavior.Cascade);

        builder.Property(r => r.TestName).HasMaxLength(SubmissionTestResult.MaxTestNameLength);   // = test_cases.name
        builder.Property(r => r.Message).HasMaxLength(SubmissionTestResult.MaxMessageLength);
        builder.Property(r => r.DetailsJson).HasColumnType("jsonb");

        builder.ToTable(t => t.HasCheckConstraint("ck_submission_test_results_measures_non_negative",
            "elapsed_micros >= 0 AND allocated_bytes >= 0"));
    }
}
