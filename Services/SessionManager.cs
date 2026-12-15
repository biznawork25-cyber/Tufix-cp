using System.Collections.Concurrent;
using System.Security.Cryptography;
using TufixCp.Models;

namespace TufixCp.Services;

/// <summary>
/// Manages HTTP-only, SameSite=Strict session cookies with 8-hour expiry.
/// </summary>
public sealed class SessionManager
{
    private readonly ConcurrentDictionary<string, SessionInfo> _sessions = new();
    private readonly TimeSpan _sessionDuration = TimeSpan.FromHours(8);

    public sealed record SessionInfo(string UserId, DateTimeOffset ExpiresAt);

    public string CreateSession(User user, HttpContext context)
    {
        var sessionId = GenerateSessionId();
        var expiresAt = DateTimeOffset.UtcNow.Add(_sessionDuration);
        _sessions[sessionId] = new SessionInfo(user.Id, expiresAt);

        context.Response.Cookies.Append("tufix-session", sessionId, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            Path = "/",
            Expires = expiresAt
        });

        return sessionId;
    }

    public bool TryGetSession(string sessionId, out SessionInfo session)
    {
        if (_sessions.TryGetValue(sessionId, out session))
        {
            if (session.ExpiresAt > DateTimeOffset.UtcNow)
            {
                return true;
            }
            _sessions.TryRemove(sessionId, out _);
        }
        return false;
    }

    public void RemoveSession(string sessionId) => _sessions.TryRemove(sessionId, out _);

    public void RemoveAllSessionsForUser(string userId)
    {
        foreach (var kvp in _sessions.Where(kvp => kvp.Value.UserId == userId).Select(kvp => kvp.Key))
        {
            _sessions.TryRemove(kvp, out _);
        }
    }

    public void CleanupExpired()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var kvp in _sessions.Where(kvp => kvp.Value.ExpiresAt <= now).Select(kvp => kvp.Key))
        {
            _sessions.TryRemove(kvp, out _);
        }
    }

    public void SignOut(HttpContext context, string sessionId)
    {
        if (!string.IsNullOrEmpty(sessionId))
        {
            _sessions.TryRemove(sessionId, out _);
        }

        context.Response.Cookies.Delete("tufix-session", new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            Path = "/"
        });
    }

    private static string GenerateSessionId()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}