namespace Nilo.Web;

/// <summary>
/// Outside localhost the dashboard is only served over HTTPS. Loopback
/// requests (local development, the test host) are exempt so plain HTTP
/// stays usable on a developer machine.
/// </summary>
public sealed class LocalhostHttpsMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.IsHttps && !IsLoopback(context.Request.Host.Host))
        {
            string url = $"https://{context.Request.Host.Value}{context.Request.PathBase}{context.Request.Path}{context.Request.QueryString}";
            context.Response.Redirect(url);
            return;
        }

        await next(context);
    }

    private static bool IsLoopback(string? host) =>
        host is not null
        && (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("127.0.0.1", StringComparison.Ordinal)
            || host.Equals("::1", StringComparison.Ordinal)
            || host.Equals("[::1]", StringComparison.Ordinal));
}
