using Microsoft.AspNetCore.Http.HttpResults;
using TufixCp.Models;

namespace TufixCp.Endpoints;

public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/health", () =>
        {
            return Results.Ok(new
            {
                status = "online",
                vehicleInterface = false,
                oemConnection = false,
                message = "Tufix CP Desk — Local simulation and workflow tool only. No vehicle network or OEM connectivity.",
                version = "2.0.0",
                timestamp = DateTimeOffset.UtcNow
            });
        });
    }
}
