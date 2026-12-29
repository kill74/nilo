using System.Globalization;
using Microsoft.Extensions.Options;

namespace Nilo.Web;

public static class AlertEndpoints
{
    public static IEndpointRouteBuilder MapAlertEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/alerts", ListAlertsAsync);
        endpoints.MapGet("/api/v1/metrics", MetricsAsync);
        return endpoints;
    }

    private static async Task<IResult> ListAlertsAsync(
        string? state,
        int? page,
        int? pageSize,
        AlertService service,
        CancellationToken cancellationToken)
    {
        bool deadOnly;
        switch ((state ?? "dead").Trim().ToLowerInvariant())
        {
            case "dead":
                deadOnly = true;
                break;
            case "pending":
                deadOnly = false;
                break;
            default:
                return Results.Problem(
                    detail: "state must be 'dead' or 'pending'.",
                    title: "Invalid alert state.",
                    statusCode: StatusCodes.Status400BadRequest);
        }

        AlertPageResponse result = await service.ListAlertsAsync(deadOnly, page, pageSize, cancellationToken);
        return Results.Ok(result);
    }

    private static async Task<IResult> MetricsAsync(
        AlertService service,
        IOptions<NiloOptions> options,
        CancellationToken cancellationToken)
    {
        AlertCounts counts = await service.GetCountsAsync(cancellationToken);
        int webhookConfigured = string.IsNullOrWhiteSpace(options.Value.WebhookUrl) ? 0 : 1;
        string body = string.Create(
            CultureInfo.InvariantCulture,
            $"# TYPE nilo_alerts_pending gauge\nnilo_alerts_pending {counts.Pending}\n" +
            $"# TYPE nilo_alerts_dead gauge\nnilo_alerts_dead {counts.Dead}\n" +
            $"# TYPE nilo_tasks_total gauge\nnilo_tasks_total {counts.Tasks}\n" +
            $"# TYPE nilo_webhook_configured gauge\nnilo_webhook_configured {webhookConfigured}\n");
        return Results.Text(body, contentType: "text/plain; version=0.0.4; charset=utf-8");
    }
}
