using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Web.Api.Features.Problems;

namespace Web.Api.Database.Configurations;

internal sealed class ProblemValidationConfiguration : IEntityTypeConfiguration<ProblemValidation>
{
    public void Configure(EntityTypeBuilder<ProblemValidation> builder)
    {
        builder.HasKey(v => v.Id);

        // Goes with its draft: deleting a draft (or publishing a draft copy, which deletes the copy) removes its runs.
        builder.HasOne<Problem>().WithMany().HasForeignKey(v => v.ProblemId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(v => new { v.ProblemId, v.CreatedAt });   // "the latest validation of this draft"

        builder.Property(v => v.Fingerprint).HasMaxLength(64).IsRequired();
        builder.Property(v => v.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(v => v.Verdict).HasConversion<string>().HasMaxLength(32);
        builder.Property(v => v.CompilerOutput).HasMaxLength(ProblemValidation.MaxCompilerOutputLength);
        builder.Property(v => v.ResultsJson).HasColumnType("jsonb");
    }
}
