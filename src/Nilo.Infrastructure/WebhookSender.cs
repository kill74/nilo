using System.Net.Http.Json;
using System.Text.Json;

namespace Nilo.Infrastructure;

/// <summary>Payload POSTed to the configured generic webhook.</summary>
public sealed record WebhookAlert(
    Guid AlertId,
    string Task,
    string FromStatus,
    string ToStatus,
    string Reason,
    DateTimeOffset At);

/// <summary>Delivers one alert to the webhook with a five-second timeout.</summary>
public sealed class WebhookSender(HttpClient httpClient)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<bool> SendAsync(string url, WebhookAlert alert, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        ArgumentNullException.ThrowIfNull(alert);

        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            using HttpResponseMessage response = await httpClient.PostAsJsonAsync(url, alert, JsonOptions, linked.Token);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return false;
        }
    }
}
