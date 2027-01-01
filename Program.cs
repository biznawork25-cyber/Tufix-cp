using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.SignalR;
using Microsoft.OpenApi.Models;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Serilog;
using TufixCp.Endpoints;
using TufixCp.Hubs;
using TufixCp.Models;
using TufixCp.Services;

// ---------------------------------------------------------------------------
// Structured logging (Serilog) — the single source of truth for logs.
// ---------------------------------------------------------------------------
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
    .Enrich.FromLogContext()
    .Enrich.WithProperty("Application", "TufixCp")
    .Enrich.WithProperty("Version", "2.0.0")
    .WriteTo.Console(
        outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext} {Message:lj}{NewLine}{Exception}")
    .WriteTo.File(
        path: "logs/tufixcp-.log",
        rollingInterval: RollingInterval.Day,
        retainedFileCountLimit: 7,
        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {SourceContext} {Message:lj}{NewLine}{Exception}")
    .CreateLogger();

try
{
    Log.Information("Tufix CP Desk starting up");

    var builder = WebApplication.CreateBuilder(args);

    // Serilog as the logging provider
    builder.Host.UseSerilog();

    // ========================================================================
    // OpenTelemetry — traces + metrics (wired but not exported by default;
    // set OTEL_EXPORTER_OTLP_ENDPOINT to send to a collector).
    // ========================================================================
    builder.Services.AddOpenTelemetry()
        .WithTracing(tracing =>
        {
            tracing
                .AddSource("TufixCp")
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation();
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT")))
                tracing.AddOtlpExporter();
        })
        .WithMetrics(metrics =>
        {
            metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation();
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT")))
                metrics.AddOtlpExporter();
        });

    // ========================================================================
    // Health checks — /api/health (liveness), /api/health/ready (readiness)
    // ========================================================================
    builder.Services.AddHealthChecks();

    // ========================================================================
    // SignalR hub — real-time notifications for work order state changes.
    // ========================================================================
    builder.Services.AddSignalR();

    // ========================================================================
    // Network Binding: strictly loopback on http://localhost:5080
    // ========================================================================
    builder.WebHost.ConfigureKestrel(options =>
    {
        options.ListenLocalhost(5080);
        options.Limits.MaxRequestBodySize = 64 * 1024; // Small requests only; no file uploads
    });

    // ========================================================================
    // OpenAPI: full metadata with Swagger UI in Development.
    // ========================================================================
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(options =>
    {
        options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "Tufix CP — Component Protection API",
            Version = "v1",
            Description = "Local component-protection simulator: cryptographic pairing, the fail-safe " +
                          "state machine, crash/tamper latch separation, and transactional NVRAM, " +
                          "exercised through a simulated ECU on a fake CAN bus. " +
                          "Sign in through /api/auth/login first — requests authenticate via the session cookie."
        });
        options.TagActionsBy(api =>
        {
            var segments = (api.RelativePath ?? "other").Split('/');
            return new[] { segments.Length > 1 ? segments[1] : segments[0] };
        });
    });

    // Required by app.UseAuthorization() below (endpoints using
    // [RequireAuthorization()], e.g. /api/vehicles, /api/modules,
    // /api/work-orders).
    builder.Services.AddAuthorization();

    // IAuthenticationService required by the authorization middleware
    // (challenge/forbid handlers resolve it). Session validation is handled by
    // the app's own middleware (single source of auth truth).
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(options =>
        {
            options.Cookie.Name = "tufix-session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.Cookie.Path = "/";
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            options.SlidingExpiration = false;
            options.Events = new CookieAuthenticationEvents
            {
                OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; },
                OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; },
                OnRedirectToReturnUrl = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; },
            };
        });

    var app = builder.Build();

    // Serilog request logging
    app.UseSerilogRequestLogging(options =>
    {
        options.GetLevel = (httpContext, elapsed, ex) =>
        {
            if (ex is not null) return Serilog.Events.LogEventLevel.Error;
            if (httpContext.Response.StatusCode >= 500) return Serilog.Events.LogEventLevel.Error;
            if (httpContext.Response.StatusCode >= 400) return Serilog.Events.LogEventLevel.Warning;
            return Serilog.Events.LogEventLevel.Information;
        };
    });

    if (app.Environment.IsDevelopment())
    {
        app.UseSwagger();
        app.UseSwaggerUI(options =>
        {
            options.SwaggerEndpoint("/swagger/v1/swagger.json", "Tufix CP API v1");
            options.DocumentTitle = "Tufix CP API";
        });
    }

    // ========================================================================
    // Persistence: per-user application data folder
    // ========================================================================
    var dataPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TufixCP",
        "data.json");

    var store = await JsonStore.OpenAsync(dataPath);
    var sessionManager = new SessionManager();
    var failureTracker = new LoginFailureTracker();

    // ========================================================================
    // Component-protection simulation (TufixCp.Domain)
    // ========================================================================
    var simulationJournalDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TufixCP",
        "simulation");
    var vehicleSimulation = new VehicleSimulationService(simulationJournalDirectory);
    app.Lifetime.ApplicationStopping.Register(vehicleSimulation.Dispose);

    // ========================================================================
    // First-Run Setup: one-time cryptographic code printed to console
    // ========================================================================
    string? bootstrapCode = await store.ReadAsync(data =>
        data.Users.Count == 0
            ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))
                .TrimEnd('=').Replace('+', '-').Replace('/', '_')
            : null);

    var firstRun = new FirstRunState { SetupCode = bootstrapCode };

    Console.WriteLine("==========================================");
    Console.WriteLine("  Tufix CP Desk — Local Workspace (Ultra Modern)");
    Console.WriteLine("==========================================");
    Console.WriteLine($"Listening:      http://localhost:5080");
    Console.WriteLine($"Data file:      {dataPath}");
    Console.WriteLine($"Sim journal:    {simulationJournalDirectory}");
    Console.WriteLine("Safety notice:  Simulation & workflow only.");
    Console.WriteLine("                No vehicle bus, OEM server, or ECU connectivity.");
    if (bootstrapCode is not null)
    {
        Console.WriteLine();
        Console.WriteLine("FIRST-RUN SETUP CODE (one-time, invalidated on use):");
        Console.WriteLine($"    {bootstrapCode}");
        Console.WriteLine();
    }
    else
    {
        Console.WriteLine("Administrator account exists. Sign in with an individual account.");
    }
    Console.WriteLine("==========================================");

    // Dummy user for constant-time verification when username not found (timing-attack mitigation)
    var dummyUser = User.Create("dummy-timing-user", "NotARealPassword-TimingOnly-1234", UserRole.Technician);

    // ========================================================================
    // Security middleware: headers + session auth + CSRF (origin check)
    // ========================================================================
    app.Use(async (context, next) =>
    {
        // Swagger UI (Development only) needs inline scripts/styles to bootstrap;
        // the workspace itself stays on the strict policy.
        if (context.Request.Path.StartsWithSegments("/swagger"))
        {
            context.Response.Headers.ContentSecurityPolicy =
                "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; " +
                "img-src 'self' data:; connect-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'";
        }
        else
        {
            context.Response.Headers.ContentSecurityPolicy =
                "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; " +
                "connect-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
        }
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers.XFrameOptions = "DENY";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Permissions-Policy"] =
            "camera=(), microphone=(), geolocation=(), payment=(), usb=(),";
        context.Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
        context.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";

        if (context.Request.Path.StartsWithSegments("/api"))
        {
            var path = context.Request.Path.Value ?? "";

            // CSRF protection: same-origin required for mutating requests
            if (context.Request.Method is not "GET" and not "HEAD")
            {
                var origin = context.Request.Headers.Origin.ToString();
                var expectedOrigin = $"{context.Request.Scheme}://{context.Request.Host}";
                if (!string.Equals(origin, expectedOrigin, StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new { error = "A same-origin request is required." });
                    return;
                }
            }

            // Public routes: setup status, bootstrap, login, logout, health
            var publicRoute =
                path.Equals("/api/auth/setup-status", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/api/auth/bootstrap", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/api/auth/login", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/api/auth/logout", StringComparison.OrdinalIgnoreCase) ||
                path.Equals("/api/health", StringComparison.OrdinalIgnoreCase);

            if (!publicRoute)
            {
                var sessionId = context.Request.Cookies["tufix-session"];
                if (string.IsNullOrEmpty(sessionId) ||
                    !sessionManager.TryGetSession(sessionId, out var session))
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await context.Response.WriteAsJsonAsync(new { error = "Sign in to use the local workspace." });
                    return;
                }

                var user = await store.ReadAsync(data =>
                    data.Users.FirstOrDefault(u => u.Id == session.UserId));

                if (user is null || user.IsDisabled)
                {
                    sessionManager.RemoveSession(sessionId);
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    await context.Response.WriteAsJsonAsync(new { error = "This account is disabled or no longer exists." });
                    return;
                }

                context.Items["user"] = user;

                context.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, user.Id),
                    new Claim(ClaimTypes.Name, user.Username),
                    new Claim(ClaimTypes.Role, user.Role.ToString()),
                }, "TufixSession"));
            }
        }

        await next();
    });

    // Security hardening: rate limiting for auth endpoints, request timeout guard.
    app.UseSecurityHardening();

    app.UseDefaultFiles();
    app.UseStaticFiles();

    // Required for endpoints that use [RequireAuthorization()]
    app.UseAuthorization();

    // ========================================================================
    // Endpoint mapping
    // ========================================================================
    app.MapAuthEndpoints(store, sessionManager, failureTracker, firstRun, dummyUser);
    app.MapUserEndpoints(store, sessionManager);
    app.MapVehicleEndpoints(store);
    app.MapModuleEndpoints(store);
    app.MapWorkOrderEndpoints(store);
    app.MapSimulatorEndpoints(store);
    app.MapComponentEndpoints(vehicleSimulation);
    app.MapAuditEndpoints(store);
    app.MapStateEndpoints(store);
    app.MapHealthEndpoints();

    // ========================================================================
    // Health check endpoints (ultra modern observability)
    // ========================================================================
    app.MapHealthChecks("/api/health/live");
    app.MapHealthChecks("/api/health/ready");

    // ========================================================================
    // SignalR hub — real-time notifications
    // ========================================================================
    app.MapHub<TufixHub>("/hub/tufix");

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Tufix CP Desk terminated unexpectedly");
    throw;
}
finally
{
    Log.CloseAndFlush();
}
