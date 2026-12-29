using Microsoft.Extensions.DependencyInjection;

namespace Nilo.Infrastructure;

public static class WebhookServiceCollectionExtensions
{
    public static IServiceCollection AddWebhookSender(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        // A redirecting receiver must not bounce alert payloads (which can
        // carry a secret-bearing URL path) to an arbitrary internal target.
        services.AddHttpClient<WebhookSender>()
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        return services;
    }
}
