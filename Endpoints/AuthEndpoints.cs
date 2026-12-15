using System.Security.Cryptography;
using System.Text;
using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Endpoints;

/// <summary>
/// Mutable holder so the one-time setup code can be invalidated across requests.
/// </summary>
public sealed class FirstRunState
{
    public string? SetupCode { get; set; }
}

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app, JsonStore store,
        SessionManager sessionManager, LoginFailureTracker failureTracker, FirstRunState firstRun, User dummyUser)
    {
        app.MapGet("/api/auth/setup-status", async () =>
        {
            var needsAdmin = await store.ReadAsync(data => data.Users.Count == 0);
            return Results.Ok(new { needsAdministrator = needsAdmin });
        });

        app.MapPost("/api/auth/bootstrap", async (BootstrapRequest request, HttpContext context) =>
        {
            if (firstRun.SetupCode is null)
                return Results.Conflict(new { error = "Administrator setup already completed." });

            // Constant-time comparison of the setup code
            var supplied = Encoding.UTF8.GetBytes(request.SetupCode ?? "");
            var expected = Encoding.UTF8.GetBytes(firstRun.SetupCode);
            var codeValid = supplied.Length == expected.Length &&
                CryptographicOperations.FixedTimeEquals(supplied, expected);

            if (!codeValid)
                return Results.Unauthorized();

            if (!ValidationHelpers.IsValidUsername(request.Username) ||
                !ValidationHelpers.IsValidPassword(request.Password))
            {
                return Results.BadRequest(new { error = "Username must be 3-32 chars (letters, numbers, . _ -). Password must be 14-128 chars." });
            }

            var user = User.Create(request.Username!.Trim(), request.Password!, UserRole.Administrator);
            var created = await store.UpdateAsync(data =>
            {
                if (data.Users.Count != 0) return false;
                data.Users.Add(user);
                AuditLogger.LogSetupCompleted(data, user);
                return true;
            });

            if (!created)
                return Results.Conflict(new { error = "Administrator setup already completed." });

            firstRun.SetupCode = null; // Invalidate immediately upon use
            sessionManager.CreateSession(user, context);
            return Results.Ok(new { user = PublicUser.From(user) });
        });

        app.MapPost("/api/auth/login", async (LoginRequest request, HttpContext context) =>
        {
            var username = request.Username?.Trim() ?? "";

            // Lockout is tracked per username per the security policy
            if (failureTracker.IsLocked(username))
            {
                var remaining = failureTracker.GetRemainingLockout(username);
                return Results.Problem(
                    $"Too many failed sign-in attempts. Locked for another {remaining?.Minutes ?? 15} minute(s).",
                    statusCode: 429);
            }

            var user = await store.ReadAsync(data =>
                data.Users.FirstOrDefault(u => string.Equals(u.Username, username, StringComparison.OrdinalIgnoreCase)));

            // Verify against a dummy account when not found so timing does not reveal valid usernames
            var verifyTarget = user ?? dummyUser;
            var validPassword = verifyTarget.VerifyPassword(request.Password ?? "");

            if (user is null || user.IsDisabled || !validPassword)
            {
                failureTracker.RecordFailure(username);
                var nowLocked = failureTracker.IsLocked(username);

                await store.UpdateAsync(data =>
                {
                    var details = nowLocked ? "Lockout applied (15 minutes)" : "Failed sign-in attempt";
                    if (user is not null)
                    {
                        AuditLogger.Log(data, AuditCategory.Account, nowLocked ? "lockout-applied" : "login-failed",
                            username, user, details);
                        if (nowLocked)
                        {
                            var idx = data.Users.FindIndex(u => u.Id == user.Id);
                            if (idx >= 0)
                                data.Users[idx] = data.Users[idx].WithFailedLogin(5, DateTimeOffset.UtcNow.AddMinutes(15));
                        }
                    }
                    return true;
                });

                return Results.Unauthorized();
            }

            failureTracker.RecordSuccess(username);
            sessionManager.CreateSession(user, context);
            return Results.Ok(new { user = PublicUser.From(user) });
        });

        app.MapPost("/api/auth/logout", (HttpContext context) =>
        {
            var sessionId = context.Request.Cookies["tufix-session"];
            sessionManager.SignOut(context, sessionId ?? "");
            return Results.NoContent();
        });

        app.MapPost("/api/auth/password", async (PasswordChangeRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;

            if (!actor.VerifyPassword(request.CurrentPassword ?? "") ||
                !ValidationHelpers.IsValidPassword(request.NewPassword))
            {
                return Results.BadRequest(new { error = "Current password must be correct and the new password must be 14-128 characters." });
            }

            var changed = await store.UpdateAsync(data =>
            {
                var index = data.Users.FindIndex(u => u.Id == actor.Id);
                if (index < 0 || !data.Users[index].VerifyPassword(request.CurrentPassword ?? ""))
                    return false;

                data.Users[index] = data.Users[index].WithPassword(request.NewPassword!);
                AuditLogger.LogPasswordChanged(data, actor);
                return true;
            });

            if (!changed) return Results.Unauthorized();

            // Invalidate all sessions; client will sign in again with the new password
            sessionManager.RemoveAllSessionsForUser(actor.Id);
            return Results.Ok(new { ok = true });
        });
    }

    public sealed record BootstrapRequest(string? SetupCode, string? Username, string? Password);
    public sealed record LoginRequest(string? Username, string? Password);
    public sealed record PasswordChangeRequest(string? CurrentPassword, string? NewPassword);
}