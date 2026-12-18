using System.Security.Cryptography;
using System.Text;
using Microsoft.OpenApi.Models;
using TufixCp.Endpoints;
using TufixCp.Models;
using TufixCp.Services;

var builder = WebApplication.CreateBuilder(args);

// ============================================================
// Network Binding: strictly loopback on http://localhost:5080
// ============================================================
builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenLocalhost(5080);
    options.Limits.MaxRequestBodySize = 64 * 1024; // Small requests only; no file uploads
});

// ============================================================
// OpenAPI: full metadata for /api/components/*, Swagger UI in Development.
// The domain and CAN simulator are wired here via the VehicleSimulationService;
// swapping FakeCanTransport for real CAN hardware means replacing that service's
// transport wiring only — nothing in TufixCp.Domain changes.
// ============================================================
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
    // Group by route area (/api/components, /api/auth, ...) so the UI reads by area.
    options.TagActionsBy(api =>
    {
        var segments = (api.RelativePath ?? "other").Split('/');
        return new[] { segments.Length > 1 ? segments[1] : segments[0] };
    });
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "Tufix CP API v1");
        options.DocumentTitle = "Tufix CP API";
    });
}

// ============================================================
// Persistence: per-user application data folder
// ============================================================
var dataPath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "TufixCP",
    "data.json");

var store = await JsonStore.OpenAsync(dataPath);
var sessionManager = new SessionManager();
var failureTracker = new LoginFailureTracker();

// ============================================================
// Component-protection simulation (TufixCp.Domain)
// Persistent pre-write snapshots under %LOCALAPPDATA%\TufixCP\simulation
// ============================================================
var simulationJournalDirectory = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "TufixCP",
    "simulation");
var vehicleSimulation = new VehicleSimulationService(simulationJournalDirectory);
app.Lifetime.ApplicationStopping.Register(vehicleSimulation.Dispose);

// ============================================================
// First-Run Setup: one-time cryptographic code printed to console
// ============================================================
string? bootstrapCode = await store.ReadAsync(data =>
    data.Users.Count == 0
        ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_')
        : null);

// Mutable holder so the bootstrap endpoint can invalidate the one-time code on use.
var firstRun = new FirstRunState { SetupCode = bootstrapCode };

Console.WriteLine("==========================================");
Console.WriteLine("  Tufix CP Desk — Local Workspace");
Console.WriteLine("==========================================");
Console.WriteLine($"Listening:      http://localhost:5080");
Console.WriteLine($"Data file:      {dataPath}");
Console.WriteLine("Safety notice:  Simulation & workflow only.");
Console.WriteLine("                No vehicle bus, OEM server, or ECU connectivity.");
Console.WriteLine($"Sim journal:    {simulationJournalDirectory}");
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

// ============================================================
// Security middleware: headers + session auth + CSRF (origin check)
// ============================================================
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
        }
    }

    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

// ============================================================
// Endpoint mapping
// ============================================================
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

app.Run();
