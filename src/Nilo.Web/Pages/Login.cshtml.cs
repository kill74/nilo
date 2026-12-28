using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace Nilo.Web.Pages;

public sealed class LoginModel(IOptions<NiloOptions> options) : PageModel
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
            return LocalRedirect(returnUrl);
        }

        ModelState.AddModelError(string.Empty, "Invalid API key.");
        return Page();
    }

    public IActionResult OnPostLogout()
    {
        Response.Cookies.Delete(DashboardAuth.CookieName, new CookieOptions { Path = "/" });
        return RedirectToPage("/Login");
    }

    private bool IsAuthenticated() =>
        DashboardAuth.IsValid(Request.Cookies[DashboardAuth.CookieName], options.Value.ApiKey);
}
