using Microsoft.Extensions.Options;

namespace Nilo.Web;

/// <summary>
/// Gates every dashboard page behind the login cookie. API paths are handled
/// by bearer auth, /health stays public, and static assets must load so the
/// login page can render.
/// </summary>
public sealed class DashboardAuthMiddleware(RequestDelegate next, IOptions<NiloOptions> options)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (IsExempt(context.Request.Path)
            || DashboardAuth.IsValid(context.Request.Cookies[DashboardAuth.CookieName], options.Value.ApiKey))
        {
            await next(context);
            return;
        }

        string returnUrl = context.Request.PathBase + context.Request.Path + context.Request.QueryString;
        context.Response.Redirect($"/Login?ReturnUrl={Uri.EscapeDataString(returnUrl)}");
    }

    private static bool IsExempt(PathString path) =>
        path.StartsWithSegments("/api")
        || path.StartsWithSegments("/health")
        || path.StartsWithSegments("/Login")
        || path.StartsWithSegments("/Error")
        || path.StartsWithSegments("/css")
        || path.Equals("/favicon.ico");
}
