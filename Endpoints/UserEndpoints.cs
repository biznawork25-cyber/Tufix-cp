using Microsoft.AspNetCore.Http.HttpResults;
using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Endpoints;

public static class UserEndpoints
{
    public static void MapUserEndpoints(this IEndpointRouteBuilder app, JsonStore store, SessionManager sessionManager)
    {
        var userGroup = app.MapGroup("/api/users").RequireAuthorization();

        userGroup.MapGet("", async (HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (actor.Role != UserRole.Administrator)
                return Results.Problem("Administrator role required.", statusCode: 403);

            var users = await store.ReadAsync(data => data.Users
                .OrderBy(u => u.Username)
                .Select(PublicUser.From)
                .ToArray());
            return Results.Ok(users);
        });

        userGroup.MapPost("", async (CreateUserRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (actor.Role != UserRole.Administrator)
                return Results.Problem("Administrator role required.", statusCode: 403);

            if (!ValidationHelpers.IsValidUsername(request.Username) ||
                !ValidationHelpers.IsValidPassword(request.Password) ||
                !Enum.TryParse<UserRole>(request.Role, true, out var role))
            {
                return Results.BadRequest(new { error = "Invalid username, password (min 14 chars), or role." });
            }

            var user = User.Create(request.Username!.Trim(), request.Password!, role);
            var created = await store.UpdateAsync(data =>
            {
                if (data.Users.Any(u => string.Equals(u.Username, user.Username, StringComparison.OrdinalIgnoreCase)))
                    return false;

                data.Users.Add(user);
                AuditLogger.LogAccountCreated(data, actor, user);
                return true;
            });

            return created
                ? Results.Created($"/api/users/{user.Id}", PublicUser.From(user))
                : Results.Conflict(new { error = "Username already exists." });
        });

        userGroup.MapPatch("/{id}", async (string id, UpdateUserRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (actor.Role != UserRole.Administrator)
                return Results.Problem("Administrator role required.", statusCode: 403);

            if (!Enum.TryParse<UserRole>(request.Role, true, out var role))
                return Results.BadRequest(new { error = "Invalid role." });

            var outcome = await store.UpdateAsync(data =>
            {
                var index = data.Users.FindIndex(u => u.Id == id);
                if (index < 0) return (UserUpdateResult?)null;

                var existing = data.Users[index];

                // Prevent self-demotion/disable
                if (existing.Id == actor.Id && (!request.IsActive || role != UserRole.Administrator))
                {
                    return new UserUpdateResult(null, "You cannot disable or demote your own administrator account.");
                }

                // Ensure at least one active admin remains
                var remainingAdmins = data.Users.Count(u =>
                    u.Role == UserRole.Administrator && !u.IsDisabled && u.Id != id);
                if (existing.Role == UserRole.Administrator && !existing.IsDisabled &&
                    (role != UserRole.Administrator || !request.IsActive) && remainingAdmins == 0)
                {
                    return new UserUpdateResult(null, "At least one active administrator must remain.");
                }

                var updated = existing with { Role = role, IsDisabled = !request.IsActive };
                data.Users[index] = updated;
                AuditLogger.LogAccountUpdated(data, actor, updated, $"Role: {role}, Active: {request.IsActive}");
                return new UserUpdateResult(updated, null);
            });

            if (outcome is null) return Results.NotFound();
            if (outcome.Error is not null) return Results.Conflict(new { error = outcome.Error });

            if (outcome.User!.IsDisabled)
            {
                sessionManager.RemoveAllSessionsForUser(outcome.User.Id);
            }

            return Results.Ok(PublicUser.From(outcome.User));
        });
    }

    public sealed record CreateUserRequest(string? Username, string? Password, string? Role);
    public sealed record UpdateUserRequest(string? Role, bool IsActive);
    public sealed record UserUpdateResult(User? User, string? Error);
}