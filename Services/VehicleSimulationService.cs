using TufixCp.Domain.Components;
using TufixCp.Domain.Diagnostics;
using TufixCp.Domain.Latches;
using TufixCp.Domain.Pairing;
using TufixCp.Domain.Security;
using TufixCp.Domain.Simulation;
using TufixCp.Domain.Tokens;
using TufixCp.Models;

namespace TufixCp.Services;

/// <summary>
/// Composes the TufixCp.Domain simulation harness for the web workspace: for each
/// simulated component it owns a <see cref="FakeCanBus"/> link (tester ↔ ECU), a
/// <see cref="SimulatedEcu"/>, a <see cref="UdsClient"/> on the tester side, and a
/// <see cref="PairingService"/> with the ECU's public key registered.
///
/// All state lives in TufixCp.Domain types; this class only wires them together and
/// maps workspace roles (<see cref="UserRole"/>) onto service-token roles. Swapping the
/// fake transport for physical CAN hardware touches nothing in the domain — this service
/// and the ECU would be replaced, not the domain.
/// </summary>
public sealed class VehicleSimulationService : IDisposable
{
    /// <summary>Simulation-only tamper unlock code (real deployments provision their own).</summary>
    public const string SimulationTamperUnlockCode = "TUFIX-UNLOCK-2718";

    private const uint RequestCanId = 0x7E0;
    private const uint ResponseCanId = 0x7E8;

    private readonly GatewayKeyRing _gateway = GatewayKeyRing.CreateNew();
    private readonly ServiceTokenIssuer _tokenIssuer;
    private readonly ServiceTokenValidator _tokenValidator;
    private readonly object _gate = new();
    private readonly Dictionary<string, Simulation> _simulations = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _journalDirectory;

    public VehicleSimulationService(string journalDirectory)
    {
        _journalDirectory = journalDirectory;
        _tokenIssuer = new ServiceTokenIssuer(_gateway);
        _tokenValidator = new ServiceTokenValidator(_gateway);
    }

    public sealed record Simulation(
        string ComponentId,
        string Vin,
        string HardwareUid,
        SimulatedEcu Ecu,
        FakeCanTransport TesterEndpoint,
        UdsClient Client,
        PairingService Pairing,
        FileStateJournal Journal);

    public sealed record ComponentStatus(
        string ComponentId,
        string Vin,
        string HardwareUid,
        string State,
        string? PairingCertificateSerial,
        IReadOnlyList<string> SafetyEvents,
        IReadOnlyList<string> TamperEvents,
        int ConsecutiveTamperAttempts,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset LastTransitionAtUtc);

    public sealed record JournalInspection(
        string ComponentId,
        bool PendingTransaction,
        string? TransactionId,
        string? Reason,
        DateTimeOffset? CreatedAtUtc,
        string? SnapshotState,
        string? SnapshotCertificateSerial);

    // ── Lifecycle ─────────────────────────────────────────────────────────────────

    public Simulation CreateComponent(string componentId, string vin, string hardwareUid)
    {
        if (string.IsNullOrWhiteSpace(componentId) || string.IsNullOrWhiteSpace(hardwareUid))
            throw new ArgumentException("Component id and hardware UID are required.");
        // VIN format (17 chars) is validated by VehicleComponent.CreateNew inside the ECU.

        lock (_gate)
        {
            if (_simulations.ContainsKey(componentId))
                throw new InvalidOperationException($"Component '{componentId}' already exists.");

            var journal = new FileStateJournal(_journalDirectory, componentId);
            var (tester, ecuSide) = FakeCanBus.CreateLink();
            tester.Open(); // tester side on-bus; the ECU side opens itself in Start()
            var ecu = SimulatedEcu.Create(componentId, vin, hardwareUid, ecuSide, journal, RequestCanId, ResponseCanId);
            ecu.Start();

            var client = new UdsClient(tester, RequestCanId, ResponseCanId);
            var pairing = new PairingService(_gateway, new Dictionary<string, string>
            {
                [hardwareUid] = Convert.ToBase64String(ecu.ComponentPublicKeySpki)
            });

            var simulation = new Simulation(componentId, vin, hardwareUid, ecu, tester, client, pairing, journal);
            _simulations.Add(componentId, simulation);
            return simulation;
        }
    }

    public IReadOnlyList<ComponentStatus> List()
    {
        lock (_gate)
            return _simulations.Values.Select(ToStatus).ToArray();
    }

    public ComponentStatus GetStatus(string componentId)
    {
        lock (_gate)
            return ToStatus(Require(componentId));
    }

    public Simulation Get(string componentId)
    {
        lock (_gate)
            return Require(componentId);
    }

    // ── Inspection: transaction journal & UDS session ─────────────────────────────

    /// <summary>
    /// Inspects the persistent pre-write journal. A pending backup means a transaction
    /// was begun but never committed — either in flight right now, or interrupted by a
    /// simulated "power loss" (it would be restored on the next ECU boot).
    /// </summary>
    public JournalInspection InspectJournal(string componentId)
    {
        var sim = Get(componentId);
        var backup = sim.Journal.TryGetPendingBackup();
        return backup is null
            ? new JournalInspection(componentId, PendingTransaction: false, null, null, null, null, null)
            : new JournalInspection(
                componentId,
                PendingTransaction: true,
                backup.TransactionId,
                backup.Reason,
                backup.CreatedAtUtc,
                backup.Snapshot.State.ToString(),
                backup.Snapshot.PairingCertificateSerial);
    }

    /// <summary>Read-only snapshot of the ECU's UDS diagnostic-session state.</summary>
    public SimulatedEcu.UdsSessionSnapshot InspectUdsSession(string componentId) =>
        Get(componentId).Ecu.GetUdsSessionSnapshot();

    // ── Pairing (full cryptographic challenge-response) ───────────────────────────

    public ComponentStatus Pair(string componentId, string vin, string hardwareUid)
    {
        var sim = Get(componentId);
        var challenge = sim.Pairing.BeginPairing(vin, hardwareUid);
        var signature = sim.Ecu.SignPairingChallenge(challenge);
        var result = sim.Pairing.CompletePairing(challenge, signature);

        if (result.Succeeded)
        {
            sim.Ecu.MarkPaired(result.Certificate!);
        }
        else
        {
            sim.Ecu.RecordPairingFailure(result);
        }

        return GetStatus(componentId);
    }

    // ── Latches, service mode, tokens ─────────────────────────────────────────────

    public ComponentStatus SimulateCrash(string componentId, SafetyEventKind kind, string source, string details)
    {
        var sim = Get(componentId);
        sim.Ecu.InjectSafetyEvent(new SafetyEvent(kind, source, DateTimeOffset.UtcNow, details));
        return GetStatus(componentId);
    }

    public ComponentStatus SimulateTamper(string componentId, TamperEventKind kind, string details)
    {
        var sim = Get(componentId);
        sim.Ecu.InjectTamperEvent(new TamperEvent(kind, "web-simulator", DateTimeOffset.UtcNow, details));
        return GetStatus(componentId);
    }

    public ComponentStatus ClearCrash(string componentId, bool hvIsolation, bool noActiveCrash, bool selfTest, UserRole actorRole)
    {
        var sim = Get(componentId);
        var token = IssueToken(actorRole, sim.Vin, ServiceOperation.ClearCrashFlags);
        var verification = new SafetyVerificationReport(
            hvIsolation, noActiveCrash, selfTest, "web-workspace", DateTimeOffset.UtcNow);
        sim.Ecu.ClearCrashFlags(verification, token);
        return GetStatus(componentId);
    }

    public ComponentStatus UnlockTamper(string componentId, string unlockCode, UserRole actorRole)
    {
        var sim = Get(componentId);
        var token = IssueToken(actorRole, sim.Vin, ServiceOperation.UnlockTamper);
        sim.Ecu.UnlockTamper(unlockCode, token);
        return GetStatus(componentId);
    }

    public ComponentStatus EnterServiceMode(string componentId, UserRole actorRole)
    {
        var sim = Get(componentId);
        var token = IssueToken(actorRole, sim.Vin, ServiceOperation.EnterServiceMode);
        sim.Ecu.EnterServiceMode(token);
        return GetStatus(componentId);
    }

    public ComponentStatus ExitServiceMode(string componentId, UserRole actorRole)
    {
        var sim = Get(componentId);
        var token = IssueToken(actorRole, sim.Vin, ServiceOperation.ExitServiceMode);
        sim.Ecu.ExitServiceMode(token);
        return GetStatus(componentId);
    }

    // ── Rollback recovery ─────────────────────────────────────────────────────────

    /// <summary>
    /// Restores the pending pre-operation snapshot into the live ECU (the same path
    /// boot-time recovery takes after a power loss). No-op when nothing is pending.
    /// </summary>
    public ComponentStatus RecoverPendingOperation(string componentId)
    {
        var sim = Get(componentId);
        sim.Ecu.RecoverPendingOperation();
        return GetStatus(componentId);
    }

    /// <summary>
    /// Issues a signed, VIN-scoped service token for the actor's role. Reviewers have no
    /// service-token role — diagnostic services are technician-level by design.
    /// </summary>
    public ServiceToken IssueToken(UserRole actorRole, string vin, ServiceOperation required)
    {
        var role = actorRole switch
        {
            UserRole.Administrator => ServiceRole.Admin,
            UserRole.Technician => ServiceRole.Technician,
            _ => (ServiceRole?)null
        };

        if (role is null || !ServiceTokenPolicy.PermittedOperations(role.Value).HasFlag(required))
            throw new ServiceAuthorizationException(
                $"Role '{actorRole}' is not authorized for '{required}' on VIN {vin}.");

        var envelope = _tokenIssuer.Issue(role.Value, vin, required, ServiceTokenPolicy.DefaultTokenLifetime, "tufix-workspace");
        var validated = _tokenValidator.Validate(envelope.Encode());
        if (!validated.IsValid || validated.Token is null)
            throw new InvalidOperationException($"Simulator issued a token that failed its own validation ({validated.Reason}).");
        return validated.Token;
    }

    // ── Helpers ───────────────────────────────────────────────────────────────────

    private Simulation Require(string componentId)
    {
        if (!_simulations.TryGetValue(componentId, out var sim))
            throw new KeyNotFoundException($"Component '{componentId}' does not exist in the simulation.");
        return sim;
    }

    private static ComponentStatus ToStatus(Simulation sim)
    {
        var c = sim.Ecu.Component;
        return new ComponentStatus(
            c.ComponentId,
            c.Vin,
            c.HardwareUid,
            c.State.ToString(),
            c.PairingCertificateSerial,
            c.Latches.SafetyEvents.Select(e => $"{e.Kind} from {e.SourceEcu} at {e.OccurredAtUtc:u}").ToArray(),
            c.Latches.TamperEvents.Select(e => $"{e.Kind} from {e.Source} at {e.OccurredAtUtc:u}").ToArray(),
            c.Latches.ConsecutiveTamperAttempts,
            c.CreatedAtUtc,
            c.LastTransitionAtUtc);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var sim in _simulations.Values)
            {
                sim.Client.Dispose();
                sim.Ecu.Dispose();
                sim.TesterEndpoint.Dispose();
            }
            _simulations.Clear();
            _gateway.Dispose();
        }
    }
}
