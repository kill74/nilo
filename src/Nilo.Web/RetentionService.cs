using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nilo.Domain;
using Nilo.Infrastructure;

namespace Nilo.Web;

/// <summary>
/// Daily retention sweep. Deletes old runs and old *sent* alerts in batches
/// when explicitly enabled in configuration. Unsent alerts (pending and
/// dead-letter) are never deleted: they are the operator's signal that
/// delivery needs attention. Disabled by default deletes nothing.
/// </summary>
public sealed partial class RetentionService(
    IServiceScopeFactory scopeFactory,
    IOptions<NiloOptions> options,
    TimeProvider timeProvider,
    ILogger<RetentionService> logger,
    TimeSpan? pollInterval = null) : BackgroundService
{
    private const int BatchSize = 500;
    private const int MaxBatchesPerTick = 20;

    private readonly TimeSpan _pollInterval = pollInterval ?? TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(_pollInterval);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                throw;
            }
#pragma warning disable CA1031 // Retention must survive a failed tick and retry on the next one.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogTickFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        NiloOptions settings = options.Value;
        if (!settings.RetentionEnabled)
        {
            return;
        }

        using IServiceScope scope = scopeFactory.CreateScope();
        NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
        DateTimeOffset now = timeProvider.GetUtcNow();

        int runsDeleted = 0;
        if (settings.RunRetentionDays is > 0)
        {
            DateTimeOffset cutoff = now.AddDays(-settings.RunRetentionDays.Value);
            runsDeleted = await DeleteBatchesAsync(
                () => db.Runs
                    .AsNoTracking()
                    .Where(r => r.FinishedAt < cutoff)
                    .OrderBy(r => r.FinishedAt)
                    .Select(r => r.Id)
                    .Take(BatchSize),
                ids => db.Runs.Where(r => ids.Contains(r.Id)),
                cancellationToken);
        }

        int alertsDeleted = 0;
        if (settings.AlertRetentionDays is > 0)
        {
            DateTimeOffset cutoff = now.AddDays(-settings.AlertRetentionDays.Value);
            alertsDeleted = await DeleteBatchesAsync(
                () => db.Alerts
                    .AsNoTracking()
                    .Where(a => a.SentAt != null && a.SentAt.Value < cutoff)
                    .OrderBy(a => a.SentAt)
                    .Select(a => a.Id)
                    .Take(BatchSize),
                ids => db.Alerts.Where(a => ids.Contains(a.Id)),
                cancellationToken);
        }

        if (runsDeleted > 0 || alertsDeleted > 0)
        {
            LogRetentionApplied(logger, runsDeleted, alertsDeleted);
        }
    }

    private static async Task<int> DeleteBatchesAsync<T>(
        Func<IQueryable<Guid>> selectIds,
        Func<List<Guid>, IQueryable<T>> queryByIds,
        CancellationToken cancellationToken)
        where T : class
    {
        int deletedTotal = 0;
        for (int batch = 0; batch < MaxBatchesPerTick; batch++)
        {
            // Fresh query per batch so deletions from the previous batch are visible.
            List<Guid> ids = await selectIds().ToListAsync(cancellationToken);
            if (ids.Count == 0)
            {
                break;
            }

            int deleted = await queryByIds(ids).ExecuteDeleteAsync(cancellationToken);
            deletedTotal += deleted;
            if (deleted < BatchSize)
            {
                break;
            }
        }

        return deletedTotal;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Retention tick failed; retrying on the next tick.")]
    private static partial void LogTickFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention deleted {RunCount} runs and {AlertCount} alerts.")]
    private static partial void LogRetentionApplied(ILogger logger, int runCount, int alertCount);
}
