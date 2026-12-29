using Microsoft.EntityFrameworkCore;
using Nilo.Domain;
using Nilo.Infrastructure;

namespace Nilo.Web;

/// <summary>
/// Read-side service for alert delivery visibility: pending and dead-letter
/// (exhausted) outbox rows plus the aggregate counts behind /health and
/// /api/v1/metrics. Alert state is derived from SentAt/Attempts, matching
/// the dispatcher's inclusion filter exactly.
/// </summary>
public sealed class AlertService(NiloDbContext db)
{
    private const int DefaultPageSize = 50;
    private const int MaxPageSize = 100;

    public async Task<AlertCounts> GetCountsAsync(CancellationToken cancellationToken)
    {
        int pending = await db.Alerts
            .AsNoTracking()
            .CountAsync(a => a.SentAt == null && a.Attempts < AlertRetry.MaxAttempts, cancellationToken);
        int dead = await db.Alerts
            .AsNoTracking()
            .CountAsync(a => a.SentAt == null && a.Attempts >= AlertRetry.MaxAttempts, cancellationToken);
        int tasks = await db.Tasks.AsNoTracking().CountAsync(cancellationToken);
        return new AlertCounts(pending, dead, tasks);
    }

    public async Task<AlertPageResponse> ListAlertsAsync(
        bool deadOnly,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        int safePage = Math.Max(page ?? 1, 1);
        int safePageSize = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);

        IQueryable<Alert> query = db.Alerts.AsNoTracking();
        query = deadOnly
            ? query.Where(a => a.SentAt == null && a.Attempts >= AlertRetry.MaxAttempts)
            : query.Where(a => a.SentAt == null && a.Attempts < AlertRetry.MaxAttempts);

        int total = await query.CountAsync(cancellationToken);
        List<AlertResponse> items = await (
            from alert in query
            join task in db.Tasks.AsNoTracking() on alert.TaskId equals task.Id
            orderby alert.CreatedAt descending, alert.Id descending
            select new AlertResponse(
                alert.Id,
                alert.TaskId,
                task.Name,
                alert.FromStatus,
                alert.ToStatus,
                alert.Reason,
                alert.CreatedAt,
                alert.SentAt,
                alert.Attempts,
                alert.NextAttemptAt))
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync(cancellationToken);

        return new AlertPageResponse(
            deadOnly ? "dead" : "pending",
            safePage,
            safePageSize,
            total,
            items);
    }
}
