using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Nilo.Web;

namespace Nilo.IntegrationTests;

public sealed partial class DashboardTests(NiloApiFactory factory) : IClassFixture<NiloApiFactory>
{
    private static readonly DateTimeOffset BaseTime = new(2027, 1, 10, 2, 0, 0, TimeSpan.Zero);

    private readonly NiloApiFactory _factory = factory;

    [Fact]
    public async Task RootWithoutLoginRedirectsToLogin()
    {
        using HttpClient client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        using HttpResponseMessage response = await client.GetAsync("/");

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Contains("/Login", response.Headers.Location?.ToString() ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoginPageIsReachableWithoutAuth()
    {
        using HttpClient client = _factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/Login");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Log in to Nilo", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoginWithWrongKeyShowsErrorAndGrantsNoAccess()
    {
        Session session = NewSession();
        string token = await session.AntiforgeryTokenAsync("/Login");

        using HttpResponseMessage response = await session.PostLoginAsync("wrong-key", token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Invalid API key", body, StringComparison.Ordinal);

        using HttpResponseMessage root = await session.GetAsync("/");
        Assert.Equal(HttpStatusCode.Found, root.StatusCode);
    }

    [Fact]
    public async Task LoginWithCorrectKeySetsHardenedCookieAndShowsTasks()
    {
        string task = UniqueTask();
        await SeedHealthyRunAsync(task);

        Session session = NewSession();
        string token = await session.AntiforgeryTokenAsync("/Login");

        using HttpResponseMessage response = await session.PostLoginAsync(NiloApiFactory.TestApiKey, token);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        string setCookie = string.Join(";", response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("nilo.auth=", setCookie, StringComparison.Ordinal);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(NiloApiFactory.TestApiKey, setCookie, StringComparison.Ordinal);

        using HttpResponseMessage home = await session.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        string body = await home.Content.ReadAsStringAsync();
        Assert.Contains(task, body, StringComparison.Ordinal);
        Assert.Contains("Healthy", body, StringComparison.Ordinal);
        Assert.Contains("250", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DetailsPageShowsRulesAndHistory()
    {
        string task = UniqueTask();
        await SeedHealthyRunAsync(task);

        Session session = await LoggedInSessionAsync();

        using HttpResponseMessage response = await session.GetAsync($"/tasks/{task}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        string body = await response.Content.ReadAsStringAsync();
        Assert.Contains(task, body, StringComparison.Ordinal);
        Assert.Contains("Run history", body, StringComparison.Ordinal);
        Assert.Contains("250", body, StringComparison.Ordinal);
        Assert.Contains("Zero tolerance", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DetailsForUnknownTaskReturns404()
    {
        Session session = await LoggedInSessionAsync();

        using HttpResponseMessage response = await session.GetAsync($"/tasks/{UniqueTask()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task LogoutClearsSession()
    {
        Session session = await LoggedInSessionAsync();
        using HttpResponseMessage home = await session.GetAsync("/");
        string homeBody = await home.Content.ReadAsStringAsync();
        string token = AntiforgeryToken(homeBody);

        using HttpResponseMessage logout = await session.PostFormAsync(
            "/Login?handler=Logout",
            [new KeyValuePair<string, string>("__RequestVerificationToken", token)]);
        Assert.Equal(HttpStatusCode.Found, logout.StatusCode);

        using HttpResponseMessage after = await session.GetAsync("/");
        Assert.Equal(HttpStatusCode.Found, after.StatusCode);
        Assert.Contains("/Login", after.Headers.Location?.ToString() ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NonLocalhostHttpRequestRedirectsToHttps()
    {
        using HttpClient client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using HttpRequestMessage request = new(HttpMethod.Get, "http://nilo.example.com/");

        using HttpResponseMessage response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.StartsWith("https://nilo.example.com/", response.Headers.Location?.ToString() ?? string.Empty, StringComparison.Ordinal);
    }

    private static string UniqueTask() => $"t{Guid.NewGuid():N}";

    private Session NewSession() =>
        new(_factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }));

    private async Task<Session> LoggedInSessionAsync()
    {
        Session session = NewSession();
        string token = await session.AntiforgeryTokenAsync("/Login");
        using HttpResponseMessage login = await session.PostLoginAsync(NiloApiFactory.TestApiKey, token);
        Assert.Equal(HttpStatusCode.Found, login.StatusCode);
        return session;
    }

    private async Task SeedHealthyRunAsync(string task)
    {
        using HttpClient api = _factory.CreateClient();
        api.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", NiloApiFactory.TestApiKey);
        PostRunRequest request = new(Guid.NewGuid(), task, BaseTime, BaseTime.AddSeconds(30), 0, 250);
        using HttpResponseMessage response = await api.PostAsJsonAsync("/api/v1/runs", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static string AntiforgeryToken(string html)
    {
        Match match = AntiforgeryPattern().Match(html);
        Assert.True(match.Success, "No antiforgery token found in the page.");
        return match.Groups[1].Value;
    }

    // Minimal cookie jar: the test host client does not persist cookies.
    private sealed class Session(HttpClient client)
    {
        private readonly Dictionary<string, string> _cookies = new(StringComparer.OrdinalIgnoreCase);

        public HttpClient Client { get; } = client;

        public async Task<string> AntiforgeryTokenAsync(string url)
        {
            using HttpResponseMessage response = await GetAsync(url);
            string body = await response.Content.ReadAsStringAsync();
            return AntiforgeryToken(body);
        }

        public Task<HttpResponseMessage> GetAsync(string url) =>
            SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url));

        public Task<HttpResponseMessage> PostFormAsync(string url, IEnumerable<KeyValuePair<string, string>> form) =>
            SendAsync(() => new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new FormUrlEncodedContent(form),
            });

        public Task<HttpResponseMessage> PostLoginAsync(string apiKey, string token) =>
            PostFormAsync(
                "/Login",
                [
                    new KeyValuePair<string, string>("ApiKey", apiKey),
                    new KeyValuePair<string, string>("__RequestVerificationToken", token),
                ]);

        private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> buildRequest)
        {
            using HttpRequestMessage request = buildRequest();
            if (_cookies.Count > 0)
            {
                request.Headers.Add("Cookie", string.Join("; ", _cookies.Select(kv => $"{kv.Key}={kv.Value}")));
            }

            HttpResponseMessage response = await Client.SendAsync(request);
            CaptureCookies(response);
            return response;
        }

        private void CaptureCookies(HttpResponseMessage response)
        {
            if (!response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? values))
            {
                return;
            }

            foreach (string value in values)
            {
                string pair = value.Split(';')[0];
                int separator = pair.IndexOf('=');
                if (separator <= 0)
                {
                    continue;
                }

                string name = pair[..separator].Trim();
                string cookieValue = pair[(separator + 1)..].Trim();
                if (cookieValue.Length == 0)
                {
                    _cookies.Remove(name);
                }
                else
                {
                    _cookies[name] = cookieValue;
                }
            }
        }
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryPattern();
}
