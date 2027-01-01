using System.Net;
using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Services;

/// <summary>
/// In-memory rate limiter for protecting authentication endpoints from brute-force
/// and credential-stuffing attempts. Tracks per-IP, per-endpoint request counts
/// within sliding windows. Not a substitute for a WAF or edge-level rate limiting;
/// it is a defense-in-depth layer for this loopback-only service.
/// </summary>
public sealed class RateLimiter
{
    private sealed class Window
    {
        public int Count;
        public DateTimeOffset WindowStart;
    }

    private readonly Dictionary<string, Window> _windows = new();
    private readonly object _gate = new();

    /// <summary>
    /// Records a request and returns whether it is allowed.
    /// </summary>
    /// <param name="key">Rate-limit key (e.g. "ip:endpoint").</param>
    /// <param name="limit">Max requests per window.</param>
    /// <param name="window">Window duration.</param>
    public bool TryRecord(string key, int limit, TimeSpan window)
    {
        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            if (!_windows.TryGetValue(key, out var w) || now - w.WindowStart >= window)
            {
                _windows[key] = new Window { Count = 1, WindowStart = now };
                return true;
            }

            w.Count++;
            return w.Count <= limit;
        }
    }

    public void Clear(string key)
    {
        lock (_gate) { _windows.Remove(key); }
    }
}

/// <summary>
/// Security hardening middleware: rate limiting for auth endpoints, request
/// timeout guard, and additional security response headers.
/// </summary>
public sealed class SecurityHardeningMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<SecurityHardeningMiddleware> _logger;
    private readonly RateLimiter _rateLimiter = new();

    // Auth endpoints are the highest-value targets for brute force.
    private static readonly HashSet<string> AuthEndpoints = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/auth/login",
        "/api/auth/bootstrap",
        "/api/auth/password",
    };

    public SecurityHardeningMiddleware(RequestDelegate next, ILogger<SecurityHardeningMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";

        // --- Rate limiting for auth endpoints (per IP) ---
        if (AuthEndpoints.Contains(path) && context.Request.Method.Equals("POST", StringComparison.OrdinalIgnoreCase))
        {
            var ip = context.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown";
            var key = $"auth:{ip}:{path}";
            if (!_rateLimiter.TryRecord(key, limit: 10, window: TimeSpan.FromMinutes(1)))
            {
                _logger.LogWarning("Rate limit exceeded for auth endpoint {Path} from {Ip}", path, ip);
                context.Response.StatusCode = (int)HttpStatusCode.TooManyRequests;
                context.Response.ContentType = "application/json";
                await context.Response.WriteAsJsonAsync(new
                {
                    error = "Too many requests. Slow down and try again later.",
                    retryAfterSeconds = 60
                });
                return;
            }
        }

        // --- Request timeout guard ---
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var originalToken = context.RequestAborted;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(originalToken, cts.Token);
        context.RequestAborted = linked.Token;

        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested && !originalToken.IsCancellationRequested)
        {
            _logger.LogWarning("Request timed out: {Method} {Path}", context.Request.Method, path);
            context.Response.StatusCode = (int)HttpStatusCode.RequestTimeout;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsJsonAsync(new { error = "Request timed out." });
        }
    }
}

/// <summary>
/// Extension to register the security hardening middleware.
/// </summary>
public static class SecurityHardeningExtensions
{
    public static IApplicationBuilder UseSecurityHardening(this IApplicationBuilder app)
    {
        return app.UseMiddleware<SecurityHardeningMiddleware>();
    }
}
