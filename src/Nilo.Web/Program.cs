using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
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

IPAddress? trustedProxyIp = null;
if (!string.IsNullOrWhiteSpace(niloOptions.TrustedProxyIp))
{
    if (!IPAddress.TryParse(niloOptions.TrustedProxyIp, out trustedProxyIp))
    {
        throw new InvalidOperationException("Nilo__TrustedProxyIp must be a valid IP address.");
    }
}

bool isTesting = builder.Environment.IsEnvironment("Testing");

// Add services to the container.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddRazorPages();
builder.Services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365));
builder.Services.AddAntiforgery(options => options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest);

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = static async (context, _) =>
    {
        HttpContext httpContext = context.HttpContext;
        ILogger<Program>? logger = httpContext.RequestServices.GetService<ILogger<Program>>();
        if (logger is not null)
        {
            string? remoteIp = httpContext.Connection.RemoteIpAddress?.ToString();
            StartupLog.LoginRateLimited(logger, remoteIp);
        }

        if (context.Lease?.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter) == true)
        {
            httpContext.Response.Headers.RetryAfter =
                ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        await Task.CompletedTask;
    };
    options.AddPolicy<string>("login", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = isTesting ? int.MaxValue : 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
});

if (trustedProxyIp is not null)
{
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.ForwardLimit = 1;
        options.KnownProxies.Add(trustedProxyIp);
    });
}

builder.Services.AddSingleton(TimeProvider.System);
string? connectionString = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "ConnectionStrings__Default is required. Set it explicitly (see docs/configuration.md).");
}
builder.Services.AddNiloInfrastructure(connectionString);
builder.Services.AddScoped<RunIngestionService>();
builder.Services.AddScoped<TaskService>();
builder.Services.AddScoped<AlertService>();
builder.Services.AddWebhookSender();
builder.Services.AddHostedService<MissingMonitorService>();
builder.Services.AddHostedService<AlertDispatchService>();
builder.Services.AddHostedService<RetentionService>();

var app = builder.Build();

// Configure the HTTP request pipeline.
app.UseMiddleware<SecurityHeadersMiddleware>();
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

if (trustedProxyIp is not null)
{
    app.UseForwardedHeaders();
}

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseMiddleware<LocalhostHttpsMiddleware>();

app.UseRouting();
app.UseRateLimiter();
app.UseMiddleware<ApiKeyAuthMiddleware>();
app.UseMiddleware<DashboardAuthMiddleware>();
app.UseAuthorization();

app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();
app.MapRunEndpoints();
app.MapTaskEndpoints();
app.MapAlertEndpoints();
app.MapGet("/health", HealthAsync);

// `--migrate` runs migrations as a one-shot step (for least-privilege
// production deployments) and exits without serving traffic; failures escape
// so the exit code is non-zero. Otherwise migrations run at startup unless
// disabled, so `docker compose up` needs no manual step. A failed startup
// migration must not crash the host: /health reports the database as down.
if (args.Contains("--migrate", StringComparer.Ordinal))
{
    using IServiceScope scope = app.Services.CreateScope();
    NiloDbContext db = scope.ServiceProvider.GetRequiredService<NiloDbContext>();
    await db.Database.MigrateAsync();
    return;
}

if (niloOptions.AutoMigrateOnStartup)
{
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
}
else
{
    StartupLog.MigrationsSkipped(app.Logger);
}

app.Run();

static async Task<IResult> HealthAsync(
    NiloDbContext db,
    AlertService alerts,
    IOptions<NiloOptions> options,
    CancellationToken cancellationToken)
{
    bool healthy = await db.Database.CanConnectAsync(cancellationToken);
    if (!healthy)
    {
        return Results.Json(
            new { status = "Unhealthy", database = "Unhealthy" },
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    // Counts ride along for operators; they never affect the Healthy verdict,
    // which stays tied to database reachability only.
    AlertCounts counts = await alerts.GetCountsAsync(cancellationToken);
    return Results.Ok(new
    {
        status = "Healthy",
        database = "Healthy",
        pendingAlerts = counts.Pending,
        deadAlerts = counts.Dead,
        webhookConfigured = !string.IsNullOrWhiteSpace(options.Value.WebhookUrl),
    });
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

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Startup migrations disabled (Nilo__AutoMigrateOnStartup=false); apply them with the --migrate one-shot mode.")]
    public static partial void MigrationsSkipped(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rate limit rejected request from {RemoteIp}.")]
    public static partial void LoginRateLimited(ILogger logger, string? remoteIp);
}
