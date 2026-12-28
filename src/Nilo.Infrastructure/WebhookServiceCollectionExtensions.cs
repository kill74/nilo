using Microsoft.Extensions.DependencyInjection;

namespace Nilo.Infrastructure;

public static class WebhookServiceCollectionExtensions
{
    public static IServiceCollection AddWebhookSender(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddHttpClient<WebhookSender>();
        return services;
    }
}
