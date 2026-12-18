using Microsoft.AspNetCore.OpenApi;
using TufixCp.Domain.Latches;
using TufixCp.Domain.Simulation;
using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Endpoints;

/// <summary>
/// Component-protection simulation endpoints over the real TufixCp.Domain pipeline:
/// cryptographic pairing, the fail-safe state machine, crash/tamper latch separation,
/// and transactional NVRAM — exercised through a simulated ECU on a fake CAN bus.
///
/// Authentication is enforced by the session middleware in Program.cs (401 before any
/// endpoint runs); role checks are per endpoint (403). Every endpoint carries full
/// OpenAPI metadata for the Swagger UI.
/// </summary>
public static class ComponentEndpoints
{
    // NOTE: no RequireAuthorization() here — no authentication scheme is registered,
    // so the default authorization policy would reject every request (even signed-in
    // session users). The Program.cs middleware is the authentication gate.

    public static void MapComponentEndpoints(this IEndpointRouteBuilder app, VehicleSimulationService simulation)
    {
        var group = app.MapGroup("/api/components");

        // ── Read access: any signed-in workspace user ─────────────────────────────

        group.MapGet("/", () => Results.Ok(simulation.List()))
            .WithOpenApi(operation =>
            {
                operation.Summary = "List all simulated components.";
                operation.Description = "Returns the current state of every component registered in the simulator, " +
                                        "including state-machine state, pairing certificate serial, and latched events.";
                return operation;
            })
            .Produces<IReadOnlyList<VehicleSimulationService.ComponentStatus>>(StatusCodes.Status200OK);

        group.MapGet("/{componentId}/status", (string componentId) =>
                Call(() => Results.Ok(simulation.GetStatus(componentId))))
            .WithOpenApi(operation =>
            {
                operation.Summary = "Get one component's protection status.";
                operation.Description = "State-machine state, pairing certificate, latched safety/tamper events, " +
                                        "and consecutive tamper-attempt count for a single component.";
                operation.Parameters[0].Description = "Component identifier, e.g. 'BCM-FRONT'.";
                return operation;
            })
            .Produces<VehicleSimulationService.ComponentStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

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
            })
            .WithOpenApi(operation =>
            {
                operation.Summary = "Create a simulated component.";
                operation.Description = "Registers a new component in the simulator: spins up a simulated ECU on its own " +
                                        "fake CAN link with a persistent pre-write journal. The component starts Unpaired. " +
                                        "Technician or Administrator role required.";
                return operation;
            })
            .Produces<VehicleSimulationService.ComponentStatus>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{componentId}/pair", (string componentId, PairRequest request, HttpContext context) =>
            {
                if (!RequireTechnician(context, out var problem)) return problem;
                return Call(() => Results.Ok(simulation.Pair(componentId, request.Vin!, request.HardwareUid!)));
            })
            .WithOpenApi(operation =>
            {
                operation.Summary = "Run the cryptographic pairing handshake.";
                operation.Description = "Executes the full ECDSA challenge-response pairing between the gateway and the " +
                                        "simulated ECU: begin challenge, ECU signature, verification and certificate issue. " +
                                        "A VIN or hardware-UID mismatch, invalid signature, replay, or lockout fails with " +
                                        "tamper evidence recorded. Technician or Administrator role required.";
                operation.Parameters[0].Description = "Component identifier to pair.";
                return operation;
            })
            .Produces<VehicleSimulationService.ComponentStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{componentId}/service-mode", (string componentId, ServiceModeRequest request, HttpContext context) =>
            {
                if (!RequireTechnician(context, out var problem)) return problem;
                return Call(() => request.Enter
                    ? Results.Ok(simulation.EnterServiceMode(componentId, ((User)context.Items["user"]!).Role))
                    : Results.Ok(simulation.ExitServiceMode(componentId, ((User)context.Items["user"]!).Role)));
            })
            .WithOpenApi(operation =>
            {
                operation.Summary = "Enter or exit service mode.";
                operation.Description = "Enters (Verified → ServiceMode) or exits (ServiceMode → Verified) service mode " +
                                        "under a signed, VIN-scoped service token. Requires an authorized service role.";
                operation.Parameters[0].Description = "Component identifier.";
                return operation;
            })
            .Produces<VehicleSimulationService.ComponentStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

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
            })
            .WithOpenApi(operation =>
            {
                operation.Summary = "Inject a crash or tamper event.";
                operation.Description = "Simulates a safety event (latches CrashLatched with preserved evidence) or a " +
                                        "tamper event (engages TamperLocked with exponential unlock cooldown). " +
                                        "kind: 'crash' or 'tamper'; eventType: a SafetyEventKind / TamperEventKind name.";
                operation.Parameters[0].Description = "Component identifier to inject the fault into.";
                return operation;
            })
            .Produces<VehicleSimulationService.ComponentStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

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
            })
            .WithOpenApi(operation =>
            {
                operation.Summary = "Clear crash flags after full safety verification.";
                operation.Description = "Administrator only. Requires the complete three-point safety verification " +
                                        "(high-voltage isolation, no active crash signals, post-crash self-test); an " +
                                        "incomplete report is refused and evidence is preserved. Succeeding transitions " +
                                        "CrashLatched → Verified and clears safety evidence.";
                operation.Parameters[0].Description = "Component identifier in the CrashLatched state.";
                return operation;
            })
            .Produces<VehicleSimulationService.ComponentStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{componentId}/tamper-unlock", (string componentId, TamperUnlockRequest request, HttpContext context) =>
            {
                if (!RequireAdministrator(context, out var problem)) return problem;
                return Call(() => Results.Ok(simulation.UnlockTamper(
                    componentId, request.UnlockCode ?? "", ((User)context.Items["user"]!).Role)));
            })
            .WithOpenApi(operation =>
            {
                operation.Summary = "Unlock a tamper-locked component.";
                operation.Description = "Administrator only. Requires the provisioning unlock code; failures record tamper " +
                                        "evidence and grow the exponential cooldown (2^attempt seconds). Unlocking never " +
                                        "wipes state — the component returns to Verified.";
                operation.Parameters[0].Description = "Component identifier in the TamperLocked state.";
                return operation;
            })
            .Produces<VehicleSimulationService.ComponentStatus>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // ── Inspection: transaction journal (rollback snapshots) & UDS session ────

        group.MapGet("/{componentId}/journal", (string componentId) =>
                Call(() => Results.Ok(simulation.InspectJournal(componentId))))
            .WithOpenApi(operation =>
            {
                operation.Summary = "Inspect the component's transaction journal.";
                operation.Description = "Reads the persistent pre-write journal. PendingTransaction=false means the last " +
                                        "operation committed cleanly; true means a transaction snapshot exists — either an " +
                                        "operation is in flight, or it was interrupted (simulated power loss) and would be " +
                                        "restored on the next ECU boot. Shows the snapshot's state so you can verify that " +
                                        "rollback never wipes downstream configuration.";
                operation.Parameters[0].Description = "Component identifier whose journal to inspect.";
                return operation;
            })
            .Produces<VehicleSimulationService.JournalInspection>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{componentId}/uds-session", (string componentId) =>
                Call(() => Results.Ok(simulation.InspectUdsSession(componentId))))
            .WithOpenApi(operation =>
            {
                operation.Summary = "Inspect the ECU's UDS diagnostic-session state.";
                operation.Description = "Read-only snapshot of the simulated ECU's 0x10 diagnostic session and 0x27 " +
                                        "security-access state: extended session active, security unlocked, and the " +
                                        "consecutive security-failure count feeding the tamper lockout.";
                operation.Parameters[0].Description = "Component identifier whose UDS session to inspect.";
                return operation;
            })
            .Produces<SimulatedEcu.UdsSessionSnapshot>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        // ── UDS diagnostic passthrough (proves the CAN/UDS stack end to end) ──────

        group.MapGet("/{componentId}/dtcs", (string componentId) =>
                Call(async () =>
                {
                    var sim = simulation.Get(componentId);
                    var dtcs = await sim.Client.ReadDtcsAsync();
                    return Results.Ok(dtcs.Select(d => new DtcEntry(
                        Code: $"0x{d.Code:X6}",
                        Status: d.Status.ToString())));
                }))
            .WithOpenApi(operation =>
            {
                operation.Summary = "Read diagnostic trouble codes over UDS (0x19).";
                operation.Description = "Sends a real UDS ReadDtcInformation request across the fake CAN bus and returns " +
                                        "the DTCs derived from latched safety and tamper events.";
                operation.Parameters[0].Description = "Component identifier to query.";
                return operation;
            })
            .Produces<IReadOnlyList<DtcEntry>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status502BadGateway);

        group.MapGet("/{componentId}/data/{did}", (string componentId, string did) =>
                Call(async () =>
                {
                    if (!ushort.TryParse(did.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out var didValue))
                        return Results.Problem("DID must be a 4-digit hex value like 'F190'.", statusCode: 400);
                    var sim = simulation.Get(componentId);
                    var value = await sim.Client.ReadDataByIdentifierAsync(didValue);
                    return Results.Ok(new DataIdentifierValue($"0x{didValue:X4}", System.Text.Encoding.UTF8.GetString(value)));
                }))
            .WithOpenApi(operation =>
            {
                operation.Summary = "Read a data identifier over UDS (0x22).";
                operation.Description = "Reads a DID from the simulated ECU across the fake CAN bus. DID 0xF190 is the VIN " +
                                        "(read-only); DIDs at or above 0xFD00 are the transactional NVRAM area.";
                operation.Parameters[0].Description = "Component identifier to query.";
                operation.Parameters[1].Description = "4-digit hex DID prefixed with '0x', e.g. '0xF190'.";
                return operation;
            })
            .Produces<DataIdentifierValue>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status502BadGateway);
    }

    public sealed record DtcEntry(string Code, string Status);
    public sealed record DataIdentifierValue(string Did, string Value);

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
