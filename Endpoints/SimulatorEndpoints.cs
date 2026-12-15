using Microsoft.AspNetCore.Http.HttpResults;
using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Endpoints;

public static class SimulatorEndpoints
{
    public static void MapSimulatorEndpoints(this IEndpointRouteBuilder app, JsonStore store)
    {
        var simGroup = app.MapGroup("/api/simulator").RequireAuthorization();

        simGroup.MapPost("/handshake", async (HandshakeRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (actor.Role is not UserRole.Administrator and not UserRole.Technician)
                return Results.Problem("Technician or Administrator role required.", statusCode: 403);

            var result = await store.ReadAsync(data =>
            {
                var vehicle = data.Vehicles.FirstOrDefault(v => v.Id == request.VehicleId);
                var module = data.Modules.FirstOrDefault(m => m.Id == request.ModuleId);

                if (vehicle is null || module is null)
                    return null;

                string status;
                string message;
                string[] effects;

                if (module.BoundVehicleId is null)
                {
                    status = "unbound";
                    message = "Demo only: this module has no demo identity binding configured.";
                    effects = ["No identity comparison possible."];
                }
                else if (module.BoundVehicleId == vehicle.Id)
                {
                    status = "match";
                    message = "Demo only: the simulated module identity matches this vehicle (Component Protection Clear).";
                    effects = ["Simulated component protection handshake would succeed."];
                }
                else
                {
                    status = "restricted";
                    message = "Demo only: the simulated identity does not match; the module would enter restricted mode (ID Mismatch).";
                    effects = ["Simulated convenience functions may be unavailable.", "No adaptation or unlock operations simulated."];
                }

                return new SimulationResult(status, vehicle.ShopLabel, module.Category, message, effects);
            });

            if (result is null)
                return Results.NotFound(new { error = "Vehicle or module not found." });

            await store.UpdateAsync(data =>
            {
                AuditLogger.LogSimulationRun(data, actor, request.VehicleId, request.ModuleId, result.Status);
                return true;
            });

            return Results.Ok(result);
        });

    }

    public sealed record HandshakeRequest(string? VehicleId, string? ModuleId);
    public sealed record SimulationResult(string Status, string VehicleLabel, string ModuleName, string Message, string[] SimulatedEffects);
}