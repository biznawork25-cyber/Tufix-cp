using TufixCp.Domain.Latches;
using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Endpoints;

/// <summary>
/// Component-protection simulation endpoints over the real TufixCp.Domain pipeline:
/// cryptographic pairing, the fail-safe state machine, crash/tamper latch separation,
/// and transactional NVRAM — exercised through a simulated ECU on a fake CAN bus.
/// </summary>
public static class ComponentEndpoints
{
    public static void MapComponentEndpoints(this IEndpointRouteBuilder app, VehicleSimulationService simulation)
    {
        var group = app.MapGroup("/api/components").RequireAuthorization();

        // ── Read access: any signed-in workspace user ─────────────────────────────

        group.MapGet("/", () => Results.Ok(simulation.List()));

        group.MapGet("/{componentId}/status", (string componentId) =>
            Call(() => Results.Ok(simulation.GetStatus(componentId))));

        // ── Mutations: Technician and Administrator (Reviewer is read-only) ───────

        group.MapPost("/", (CreateComponentRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (actor.Role is not (UserRole.Administrator or UserRole.Technician))
                return Results.Problem("Technician or Administrator role required.", statusCode: 403);

            return Call(() =>
            {
                simulation.CreateComponent(request.ComponentId!, request.Vin!, request.HardwareUid!);
                return Results.Created($"/api/components/{request.ComponentId}/status", simulation.GetStatus(request.ComponentId!));
            });
        });

        group.MapPost("/{componentId}/pair", (string componentId, PairRequest request, HttpContext context) =>
        {
            if (!RequireTechnician(context, out var problem)) return problem;
            return Call(() => Results.Ok(simulation.Pair(componentId, request.Vin!, request.HardwareUid!)));
        });

        group.MapPost("/{componentId}/service-mode", (string componentId, ServiceModeRequest request, HttpContext context) =>
        {
            if (!RequireTechnician(context, out var problem)) return problem;
            return Call(() => request.Enter
                ? Results.Ok(simulation.EnterServiceMode(componentId, ((User)context.Items["user"]!).Role))
                : Results.Ok(simulation.ExitServiceMode(componentId, ((User)context.Items["user"]!).Role)));
        });

        group.MapPost("/{componentId}/simulate-fault", (string componentId, FaultRequest request, HttpContext context) =>
        {
            if (!RequireTechnician(context, out var problem)) return problem;
            return Call(() => request.Kind?.ToLowerInvariant() switch
            {
                "crash" => Results.Ok(simulation.SimulateCrash(componentId,
                    ParseSafetyKind(request.EventType), request.Source ?? "simulator", request.Details ?? "Injected via simulator endpoint.")),
                "tamper" => Results.Ok(simulation.SimulateTamper(componentId,
                    ParseTamperKind(request.EventType), request.Details ?? "Injected via simulator endpoint.")),
                _ => Results.Problem("kind must be 'crash' or 'tamper'.", statusCode: 400)
            });
        });

        // ── Crash-flag clearing and tamper unlock: Administrator only ─────────────
        // (maps onto the domain's MasterTech/Admin roles; the workspace has no
        //  separate MasterTech role, so these are effectively Admin-only here)

        group.MapPost("/{componentId}/clear-crash", (string componentId, ClearCrashRequest request, HttpContext context) =>
        {
            if (!RequireAdministrator(context, out var problem)) return problem;
            return Call(() => Results.Ok(simulation.ClearCrash(
                componentId,
                request.HighVoltageIsolationVerified ?? false,
                request.NoActiveCrashSignals ?? false,
                request.PostCrashSelfTestPassed ?? false,
                ((User)context.Items["user"]!).Role)));
        });

        group.MapPost("/{componentId}/tamper-unlock", (string componentId, TamperUnlockRequest request, HttpContext context) =>
        {
            if (!RequireAdministrator(context, out var problem)) return problem;
            return Call(() => Results.Ok(simulation.UnlockTamper(
                componentId, request.UnlockCode ?? "", ((User)context.Items["user"]!).Role)));
        });

        // ── UDS diagnostic passthrough (proves the CAN/UDS stack end to end) ──────

        group.MapGet("/{componentId}/dtcs", (string componentId) =>
            Call(async () =>
            {
                var sim = simulation.Get(componentId);
                var dtcs = await sim.Client.ReadDtcsAsync();
                return Results.Ok(dtcs.Select(d => new
                {
                    code = $"0x{d.Code:X6}",
                    status = d.Status.ToString()
                }));
            }));

        group.MapGet("/{componentId}/data/{did}", (string componentId, string did) =>
            Call(async () =>
            {
                if (!ushort.TryParse(did.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out var didValue))
                    return Results.Problem("DID must be a 4-digit hex value like 'F190'.", statusCode: 400);
                var sim = simulation.Get(componentId);
                var value = await sim.Client.ReadDataByIdentifierAsync(didValue);
                return Results.Ok(new { did = $"0x{didValue:X4}", value = System.Text.Encoding.UTF8.GetString(value) });
            }));
    }

    private static bool RequireTechnician(HttpContext context, out IResult problem)
    {
        problem = null!;
        var actor = (User)context.Items["user"]!;
        if (actor.Role is not (UserRole.Administrator or UserRole.Technician))
        {
            problem = Results.Problem("Technician or Administrator role required.", statusCode: 403);
            return false;
        }
        return true;
    }

    private static bool RequireAdministrator(HttpContext context, out IResult problem)
    {
        problem = null!;
        if (((User)context.Items["user"]!).Role is not UserRole.Administrator)
        {
            problem = Results.Problem("Administrator role required.", statusCode: 403);
            return false;
        }
        return true;
    }

    private static IResult Call(Func<IResult> action)
    {
        try
        {
            return action();
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Results.Problem(ex.Message, statusCode: 409);
        }
        catch (ArgumentException ex)
        {
            return Results.Problem(ex.Message, statusCode: 400);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Results.Problem(ex.Message, statusCode: 403);
        }
    }

    private static IResult Call(Func<Task<IResult>> action)
    {
        try
        {
            return action().GetAwaiter().GetResult();
        }
        catch (KeyNotFoundException ex)
        {
            return Results.NotFound(new { error = ex.Message });
        }
        catch (TufixCp.Domain.Diagnostics.UdsException ex)
        {
            return Results.Problem(ex.Message, statusCode: 502);
        }
        catch (InvalidOperationException ex)
        {
            return Results.Problem(ex.Message, statusCode: 409);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Results.Problem(ex.Message, statusCode: 403);
        }
    }

    private static SafetyEventKind ParseSafetyKind(string? eventType) =>
        Enum.TryParse<SafetyEventKind>(eventType, ignoreCase: true, out var kind) ? kind : SafetyEventKind.CrashSignal;

    private static TamperEventKind ParseTamperKind(string? eventType) =>
        Enum.TryParse<TamperEventKind>(eventType, ignoreCase: true, out var kind) ? kind : TamperEventKind.InvalidPairingResponse;

    public sealed record CreateComponentRequest(string? ComponentId, string? Vin, string? HardwareUid);
    public sealed record PairRequest(string? Vin, string? HardwareUid);
    public sealed record ServiceModeRequest(bool Enter);
    public sealed record FaultRequest(string? Kind, string? EventType, string? Source, string? Details);
    public sealed record ClearCrashRequest(bool? HighVoltageIsolationVerified, bool? NoActiveCrashSignals, bool? PostCrashSelfTestPassed);
    public sealed record TamperUnlockRequest(string? UnlockCode);
}
