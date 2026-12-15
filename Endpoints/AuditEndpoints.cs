using Microsoft.AspNetCore.Http.HttpResults;
using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Endpoints;

public static class AuditEndpoints
{
    public static void MapAuditEndpoints(this IEndpointRouteBuilder app, JsonStore store)
    {
        var auditGroup = app.MapGroup("/api/audit").RequireAuthorization();

        auditGroup.MapGet("", async (HttpContext context,
            string? category, string? actor, string? action, string? targetId,
            int limit = 250, int offset = 0) =>
        {
            var user = (User)context.Items["user"]!;

            var events = await store.ReadAsync(data =>
            {
                var query = data.AuditEvents.AsEnumerable();

                // Role-based filtering: reviewers/admins see all, technicians see own
                if (user.Role == UserRole.Technician)
                {
                    query = query.Where(e => e.ActingUsername == user.Username);
                }

                if (!string.IsNullOrWhiteSpace(category) && Enum.TryParse<AuditCategory>(category, true, out var cat))
                    query = query.Where(e => e.Category == cat);

                if (!string.IsNullOrWhiteSpace(actor))
                    query = query.Where(e => e.ActingUsername.Contains(actor, StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrWhiteSpace(action))
                    query = query.Where(e => e.Action.Contains(action, StringComparison.OrdinalIgnoreCase));

                if (!string.IsNullOrWhiteSpace(targetId))
                    query = query.Where(e => e.TargetId.Contains(targetId, StringComparison.OrdinalIgnoreCase));

                return query
                    .OrderByDescending(e => e.TimestampUtc)
                    .Skip(offset)
                    .Take(Math.Min(limit, 500))
                    .ToArray();
            });

            return Results.Ok(events);
        });

        auditGroup.MapGet("/categories", () =>
        {
            var categories = Enum.GetValues<AuditCategory>().Select(c => c.ToString()).ToArray();
            return Results.Ok(categories);
        });

    }
}