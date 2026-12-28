using Microsoft.EntityFrameworkCore;
using Nilo.Domain;

namespace Nilo.Infrastructure;

public sealed class NiloDbContext(DbContextOptions<NiloDbContext> options) : DbContext(options)
{
    public DbSet<MonitoredTask> Tasks => Set<MonitoredTask>();

    public DbSet<JobRun> Runs => Set<JobRun>();

    public DbSet<Alert> Alerts => Set<Alert>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NiloDbContext).Assembly);
    }
}
