using Microsoft.AspNetCore.Http.HttpResults;
using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Endpoints;

public static class ModuleEndpoints
{
    public static void MapModuleEndpoints(this IEndpointRouteBuilder app, JsonStore store)
    {
        var moduleGroup = app.MapGroup("/api/modules").RequireAuthorization();

        moduleGroup.MapGet("", async (HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (!CanManageRecords(actor))
                return Results.Problem("Technician or Administrator role required.", statusCode: 403);

            var modules = await store.ReadAsync(data => data.Modules
                .OrderByDescending(m => m.CreatedAt)
                .ToArray());
            return Results.Ok(modules);
        });

        moduleGroup.MapPost("", async (CreateModuleRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (!CanManageRecords(actor))
                return Results.Problem("Technician or Administrator role required.", statusCode: 403);

            var errors = new Dictionary<string, string[]>();
            AddTextError(errors, "category", request.Category, 1, 40);

            if (!ValidationHelpers.IsValidFourCharSuffix(request.InventorySuffix))
                errors["inventorySuffix"] = ["Enter exactly 4 alphanumeric characters for inventory suffix."];

            if (!ValidationHelpers.IsValidCategory(request.Category))
                errors["category"] = ["Choose a supported module category."];

            if (request.BoundVehicleId is not null)
            {
                var vehicleExists = await store.ReadAsync(data => data.Vehicles.Any(v => v.Id == request.BoundVehicleId));
                if (!vehicleExists)
                    errors["boundVehicleId"] = ["Selected vehicle not found in this workspace."];
            }

            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            var module = new Module(
                Guid.NewGuid().ToString("N"),
                request.Category!.Trim(),
                ValidationHelpers.ToUpperSuffix(request.InventorySuffix)!,
                request.BoundVehicleId,
                DateTimeOffset.UtcNow,
                actor.Id
            );

            await store.UpdateAsync(data =>
            {
                data.Modules.Add(module);
                AuditLogger.LogModuleCreated(data, actor, module);
                return true;
            });

            return Results.Created($"/api/modules/{module.Id}", module);
        });

    }

    private static bool CanManageRecords(User user) => user.Role is UserRole.Administrator or UserRole.Technician;

    private static void AddTextError(Dictionary<string, string[]> errors, string field, string? value, int min, int max)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length < min || value.Trim().Length > max)
        {
            errors[field] = [$"Enter between {min} and {max} characters."];
        }
    }

    public sealed record CreateModuleRequest(string? Category, string? InventorySuffix, string? BoundVehicleId);
}