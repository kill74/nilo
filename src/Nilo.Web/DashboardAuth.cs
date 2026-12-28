using System.Security.Cryptography;
using System.Text;

namespace Nilo.Web;

/// <summary>
/// Dashboard session cookie. The cookie carries the SHA-256 of the API key,
/// never the key itself, and is validated in constant time on every request.
/// </summary>
internal static class DashboardAuth
{
    public const string CookieName = "nilo.auth";

    public static string TokenFor(string apiKey) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(apiKey)));

    public static bool IsValid(string? cookieValue, string apiKey) =>
        !string.IsNullOrEmpty(apiKey)
        && !string.IsNullOrEmpty(cookieValue)
        && ApiKeyAuthMiddleware.FixedEquals(TokenFor(apiKey), cookieValue);
}
