using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Nilo.Web.Pages;

public sealed partial class LoginModel(IOptions<NiloOptions> options, ILogger<LoginModel> logger) : PageModel
{
    [BindProperty]
    public string ApiKey { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public IActionResult OnGet()
    {
        if (IsAuthenticated())
        {
            return RedirectToPage("/Index");
        }

        return Page();
    }

    public IActionResult OnPost()
    {
        string? remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
        string expected = options.Value.ApiKey;
        if (!string.IsNullOrEmpty(expected) && ApiKeyAuthMiddleware.FixedEquals(expected, ApiKey))
        {
            Response.Cookies.Append(
                DashboardAuth.CookieName,
                DashboardAuth.TokenFor(expected),
                new CookieOptions
                {
                    HttpOnly = true,
                    Secure = true,
                    SameSite = SameSiteMode.Strict,
                    Path = "/",
                });
            string returnUrl = ReturnUrl is not null && Url.IsLocalUrl(ReturnUrl) ? ReturnUrl : "/";
            LogLoginSucceeded(logger, remoteIp);
            return LocalRedirect(returnUrl);
        }

        LogLoginFailed(logger, remoteIp);
        ModelState.AddModelError(string.Empty, "Invalid API key.");
        return Page();
    }

    public IActionResult OnPostLogout()
    {
        string? remoteIp = HttpContext.Connection.RemoteIpAddress?.ToString();
        LogLogout(logger, remoteIp);
        Response.Cookies.Delete(
            DashboardAuth.CookieName,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = "/",
            });
        return RedirectToPage("/Login");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Dashboard login succeeded from {RemoteIp}.")]
    private static partial void LogLoginSucceeded(ILogger logger, string? remoteIp);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Dashboard login failed from {RemoteIp}.")]
    private static partial void LogLoginFailed(ILogger logger, string? remoteIp);

    [LoggerMessage(Level = LogLevel.Information, Message = "Dashboard logout from {RemoteIp}.")]
    private static partial void LogLogout(ILogger logger, string? remoteIp);

    private bool IsAuthenticated() =>
        DashboardAuth.IsValid(Request.Cookies[DashboardAuth.CookieName], options.Value.ApiKey);
}
