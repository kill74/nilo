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
        Environment.SetEnvironmentVariable("NILO_API_KEY", TestApiKey);
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", _container.GetConnectionString());
    }

    public new async Task DisposeAsync()
    {
        await _container.DisposeAsync();
        await base.DisposeAsync();
    }
}
