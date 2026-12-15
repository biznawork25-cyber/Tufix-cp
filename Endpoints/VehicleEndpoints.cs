using Microsoft.AspNetCore.Http.HttpResults;
using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Endpoints;

public static class VehicleEndpoints
{
    public static void MapVehicleEndpoints(this IEndpointRouteBuilder app, JsonStore store)
    {
        var vehicleGroup = app.MapGroup("/api/vehicles").RequireAuthorization();

        vehicleGroup.MapGet("", async (HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (!CanManageRecords(actor))
                return Results.Problem("Technician or Administrator role required.", statusCode: 403);

            var vehicles = await store.ReadAsync(data => data.Vehicles
                .OrderByDescending(v => v.CreatedAt)
                .ToArray());
            return Results.Ok(vehicles);
        });

        vehicleGroup.MapPost("", async (CreateVehicleRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (!CanManageRecords(actor))
                return Results.Problem("Technician or Administrator role required.", statusCode: 403);

            var errors = new Dictionary<string, string[]>();
            AddTextError(errors, "shopLabel", request.ShopLabel, 1, 60);
            AddTextError(errors, "make", request.Make, 1, 40);
            AddTextError(errors, "model", request.Model, 1, 50);

            if (!ValidationHelpers.IsValidVinSuffix(request.VinSuffix))
                errors["vinSuffix"] = ["Enter exactly 4 alphanumeric characters (I, O, Q excluded)."];

            if (!ValidationHelpers.IsValidYear(request.Year))
                errors["year"] = ["Enter a valid model year (1950 - current+2)."];

            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            var vehicle = new Vehicle(
                Guid.NewGuid().ToString("N"),
                request.ShopLabel!.Trim(),
                request.Make!.Trim(),
                request.Model!.Trim(),
                request.Year,
                ValidationHelpers.ToUpperSuffix(request.VinSuffix)!,
                DateTimeOffset.UtcNow,
                actor.Id
            );

            await store.UpdateAsync(data =>
            {
                data.Vehicles.Add(vehicle);
                AuditLogger.LogVehicleCreated(data, actor, vehicle);
                return true;
            });

            return Results.Created($"/api/vehicles/{vehicle.Id}", vehicle);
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

    public sealed record CreateVehicleRequest(string? ShopLabel, string? VinSuffix, string? Make, string? Model, int Year);
}