using Microsoft.AspNetCore.Http.HttpResults;
using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Endpoints;

public static class StateEndpoints
{
    public static void MapStateEndpoints(this IEndpointRouteBuilder app, JsonStore store)
    {
        app.MapGet("/api/state", async (HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;

            var snapshot = await store.ReadAsync(data => new StateResponse(
                data.Vehicles.OrderByDescending(v => v.CreatedAt).ToArray(),
                data.Modules.OrderByDescending(m => m.CreatedAt).ToArray(),
                data.WorkOrders.OrderByDescending(w => w.CreatedAt).ToArray(),
                actor.Role == UserRole.Administrator
                    ? data.Users.OrderBy(u => u.Username).Select(PublicUser.From).ToArray()
                    : [],
                actor.Role is UserRole.Administrator or UserRole.Reviewer
                    ? data.AuditEvents.OrderByDescending(e => e.TimestampUtc).Take(250).ToArray()
                    : data.AuditEvents
                        .Where(e => e.ActingUsername == actor.Username)
                        .OrderByDescending(e => e.TimestampUtc)
                        .Take(250)
                        .ToArray(),
                PublicUser.From(actor)
            ));

            return Results.Ok(snapshot);
        });

    }

    public sealed record StateResponse(
        Vehicle[] Vehicles,
        Module[] Modules,
        WorkOrder[] WorkOrders,
        PublicUser[] Users,
        AuditEvent[] AuditEvents,
        PublicUser CurrentUser);
}