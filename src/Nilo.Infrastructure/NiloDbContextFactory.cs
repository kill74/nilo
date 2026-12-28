using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Nilo.Infrastructure;

/// <summary>Lets EF tooling build the context without a running web host.</summary>
public sealed class NiloDbContextFactory : IDesignTimeDbContextFactory<NiloDbContext>
{
    public NiloDbContext CreateDbContext(string[] args)
    {
        string connectionString =
            Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Server=localhost,1433;Database=Nilo;User Id=sa;Password=Your_strong_password1;TrustServerCertificate=True";
        DbContextOptions<NiloDbContext> options = new DbContextOptionsBuilder<NiloDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsAssembly(typeof(NiloDbContext).Assembly.GetName().Name))
            .Options;
        return new NiloDbContext(options);
    }
}
