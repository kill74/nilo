using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nilo.Domain;

namespace Nilo.Infrastructure;

internal sealed class JobRunConfiguration : IEntityTypeConfiguration<JobRun>
{
    public void Configure(EntityTypeBuilder<JobRun> builder)
    {
        builder.ToTable("Runs");
        builder.HasKey(r => r.Id);

        builder.HasOne<MonitoredTask>()
            .WithMany()
            .HasForeignKey(r => r.TaskId)
            .OnDelete(DeleteBehavior.Cascade);

        // The dashboard and the median rule both read newest-first per task.
        builder.HasIndex(r => new { r.TaskId, r.FinishedAt })
            .IsDescending(false, true);
    }
}
