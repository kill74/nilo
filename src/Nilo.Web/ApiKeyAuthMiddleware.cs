using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Nilo.Web;

/// <summary>
/// Requires a valid Bearer API key on every /api request. The comparison runs
/// over fixed-length SHA-256 hashes so its timing does not depend on the key.
/// </summary>
public sealed class ApiKeyAuthMiddleware(RequestDelegate next, IOptions<NiloOptions> options)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/api") && !HasValidKey(context))
        {
            ProblemDetails problem = new()
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Unauthorized",
                Detail = "A valid Bearer API key is required.",
            };
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            context.Response.ContentType = "application/problem+json";
            context.Response.Headers.WWWAuthenticate = "Bearer";
            await context.Response.Body.WriteAsync(
                JsonSerializer.SerializeToUtf8Bytes(problem, JsonOptions),
                context.RequestAborted);
            return;
        }

        await next(context);
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private bool HasValidKey(HttpContext context)
    {
        string expected = options.Value.ApiKey;
        if (string.IsNullOrEmpty(expected))
        {
            return false;
        }

        string? header = context.Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        if (string.IsNullOrEmpty(header) || !header.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        string provided = header[prefix.Length..].Trim();
        byte[] expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        byte[] providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        return CryptographicOperations.FixedTimeEquals(expectedHash, providedHash);
    }

    /// <summary>Constant-time check shared with the dashboard cookie validation.</summary>
    internal static bool FixedEquals(string expected, string provided)
    {
        byte[] expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        byte[] providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided));
        return CryptographicOperations.FixedTimeEquals(expectedHash, providedHash);
    }
}
