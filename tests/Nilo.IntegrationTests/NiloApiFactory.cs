using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nilo.Infrastructure;
using Testcontainers.MsSql;

namespace Nilo.IntegrationTests;

/// <summary>
/// Boots the real web host against a throwaway SQL Server container.
/// The container connection string replaces the application's registration
/// through ConfigureTestServices, like a deployment would inject it.
/// </summary>
public sealed class NiloApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestApiKey = "integration-test-api-key";

    private readonly MsSqlContainer _container =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

    public WebhookStub Webhook { get; private set; } = null!;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<DbContextOptions<NiloDbContext>>();
            services.AddDbContext<NiloDbContext>(options =>
                options.UseSqlServer(
                    _container.GetConnectionString(),
                    sql => sql.MigrationsAssembly(typeof(NiloDbContext).Assembly.GetName().Name)));
        });
    }

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        int webhookPort = FreePort();
        Webhook = new WebhookStub(webhookPort);
        Environment.SetEnvironmentVariable("NILO_API_KEY", TestApiKey);
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", _container.GetConnectionString());
        Environment.SetEnvironmentVariable("Nilo__WebhookUrl", $"http://127.0.0.1:{webhookPort}/hook");
    }

    public new async Task DisposeAsync()
    {
        Webhook?.Dispose();
        await _container.DisposeAsync();
        await base.DisposeAsync();
    }

    private static int FreePort()
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
