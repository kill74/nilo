using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Nilo.Domain;

namespace Nilo.Infrastructure;

internal sealed class MonitoredTaskConfiguration : IEntityTypeConfiguration<MonitoredTask>
{
    public void Configure(EntityTypeBuilder<MonitoredTask> builder)
    {
        builder.ToTable("Tasks");
        builder.HasKey(t => t.Id);

        builder.Property(t => t.Name).HasMaxLength(64).IsRequired();
        builder.HasIndex(t => t.Name).IsUnique();

        builder.Property(t => t.Status)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired();

        // A ratio such as 0.125 needs more than the default two decimal places.
        builder.Property(t => t.MinRatio).HasPrecision(18, 6);

        builder.Property(t => t.WarnExitCodes)
            .HasConversion(WarnExitCodesConverter)
            .Metadata.SetValueComparer(WarnExitCodesComparer);

        builder.Property(t => t.RowVersion).IsRowVersion();
    }

    // Stored as a flat "2,3,7" list: exit-code sets are tiny and never queried per element.
    private static readonly ValueConverter<List<int>, string> WarnExitCodesConverter = new(
        v => string.Join(",", v.Select(i => i.ToString(CultureInfo.InvariantCulture))),
        v => string.IsNullOrWhiteSpace(v)
            ? new List<int>()
            : v.Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => int.Parse(s, CultureInfo.InvariantCulture))
                .ToList());

    private static readonly ValueComparer<List<int>> WarnExitCodesComparer = new(
        (a, b) => EqualsWarnCodes(a, b),
        v => HashWarnCodes(v),
        v => new List<int>(v));

    private static bool EqualsWarnCodes(List<int>? a, List<int>? b)
    {
        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        return a.Count == b.Count && a.SequenceEqual(b);
    }

    private static int HashWarnCodes(List<int> value) => value.Aggregate(0, HashCode.Combine);
}
