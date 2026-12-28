using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Nilo.Domain;

namespace Nilo.Infrastructure;

internal sealed class AlertConfiguration : IEntityTypeConfiguration<Alert>
{
    public void Configure(EntityTypeBuilder<Alert> builder)
    {
        builder.ToTable("Alerts");
        builder.HasKey(a => a.Id);

        builder.Property(a => a.FromStatus)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();
        builder.Property(a => a.ToStatus)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();
        builder.Property(a => a.Reason).IsRequired();

        builder.HasOne<MonitoredTask>()
            .WithMany()
            .HasForeignKey(a => a.TaskId)
            .OnDelete(DeleteBehavior.Cascade);

        // The dispatcher polls for due, unsent alerts.
        builder.HasIndex(a => new { a.SentAt, a.NextAttemptAt });
    }
}
