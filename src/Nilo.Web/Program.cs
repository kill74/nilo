using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Nilo.Infrastructure;
using Nilo.Web;

var builder = WebApplication.CreateBuilder(args);

NiloOptions niloOptions = new();
builder.Configuration.GetSection(NiloOptions.SectionName).Bind(niloOptions);
if (string.IsNullOrWhiteSpace(niloOptions.ApiKey))
{
    // Agent and server share the NILO_API_KEY environment variable name.
    niloOptions.ApiKey = Environment.GetEnvironmentVariable("NILO_API_KEY") ?? string.Empty;
}

builder.Services.AddSingleton(Options.Create(niloOptions));

// Add services to the container.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddRazorPages();
builder.Services.AddSingleton(TimeProvider.System);
string? configuredConnectionString = builder.Configuration.GetConnectionString("Default");
string connectionString = string.IsNullOrWhiteSpace(configuredConnectionString)
    ? "Server=localhost,1433;Database=Nilo;User Id=sa;Password=Your_strong_password1;TrustServerCertificate=True"
    : configuredConnectionString;
builder.Services.AddNiloInfrastructure(connectionString);
builder.Services.AddScoped<RunIngestionService>();
builder.Services.AddScoped<TaskService>();
builder.Services.AddWebhookSender();
builder.Services.AddHostedService<MissingMonitorService>();
builder.Services.AddHostedService<AlertDispatchService>();

var app = builder.Build();

// Configure the HTTP request pipeline.
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        ILogger<Program> logger = context.RequestServices.GetRequiredService<ILogger<Program>>();
        Exception? error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        if (error is not null)
        {
            StartupLog.UnhandledException(logger, error, context.Request.Path.ToString());
        }

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.ContentType = "application/problem+json";
            ProblemDetails problem = new()
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "Internal Server Error",
                Detail = "An unexpected error occurred.",
            };
            await context.Response.WriteAsJsonAsync(problem, context.RequestAborted);
        }
        else
        {
            context.Response.ContentType = "text/plain";
            await context.Response.WriteAsync("An unexpected error occurred.", context.RequestAborted);
        }
    });
});

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseMiddleware<LocalhostHttpsMiddleware>();

app.UseRouting();
app.UseMiddleware<ApiKeyAuthMiddleware>();
app.UseMiddleware<DashboardAuthMiddleware>();
app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();
app.MapRunEndpoints();
app.MapTaskEndpoints();
app.MapGet("/health", HealthAsync);

// Migrate at startup so `docker compose up` needs no manual step. A failed
// migration must not crash the host: /health reports the database as down.
using (IServiceScope scope = app.Services.CreateScope())
{
    NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
    try
    {
        await db.Database.MigrateAsync();
    }
#pragma warning disable CA1031 // Startup must survive any database failure; /health surfaces it.
    catch (Exception ex)
#pragma warning restore CA1031
    {
        StartupLog.MigrationFailed(app.Logger, ex);
    }
}

app.Run();

static async Task<IResult> HealthAsync(NiloDbContext db, CancellationToken cancellationToken)
{
    bool healthy = await db.Database.CanConnectAsync(cancellationToken);
    return healthy
        ? Results.Ok(new { status = "Healthy", database = "Healthy" })
        : Results.Json(new { status = "Unhealthy", database = "Unhealthy" }, statusCode: StatusCodes.Status503ServiceUnavailable);
}

public partial class Program;

internal static partial class StartupLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception while processing {Path}.")]
    public static partial void UnhandledException(ILogger logger, Exception exception, string path);

    [LoggerMessage(
        Level = LogLevel.Error,
        Message = "Database migration failed; /health will report the database as Unhealthy.")]
    public static partial void MigrationFailed(ILogger logger, Exception exception);
}
