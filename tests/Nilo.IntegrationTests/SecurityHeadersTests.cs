using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Nilo.IntegrationTests;

public sealed class SecurityHeadersTests(NiloApiFactory factory) : IClassFixture<NiloApiFactory>
{
    private readonly NiloApiFactory _factory = factory;

    [Fact]
    public async Task LoginPageReturnsBaselineSecurityHeaders()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/Login");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("default-src 'self'", Header(response, "Content-Security-Policy"));
        Assert.Contains("frame-ancestors 'none'", Header(response, "Content-Security-Policy"));
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
        Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
    }

    private static string Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out IEnumerable<string>? values)
            ? string.Join(", ", values)
            : string.Empty;
}
