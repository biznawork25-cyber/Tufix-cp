using System.Security.Cryptography;
using TufixCp.Domain.Components;
using TufixCp.Domain.Diagnostics;
using TufixCp.Domain.Latches;
using TufixCp.Domain.Pairing;
using TufixCp.Domain.Tokens;

namespace TufixCp.Domain.Simulation;

/// <summary>
/// A stateful, single-ECU simulator speaking UDS over an <see cref="ICanTransport"/>
/// endpoint, backed by the real domain: an immutable <see cref="VehicleComponent"/>
/// aggregate, a <see cref="IStateJournal"/> for transactional writes (power-loss safe),
/// and a <see cref="CrashLatchManager"/> for safety/tamper separation.
///
/// UDS behavior:
/// <list type="bullet">
/// <item>0x22 ReadDataByIdentifier — DID 0xF190 (VIN, read-only) and DID ≥ 0xFD00 (NVRAM).</item>
/// <item>0x2E WriteDataByIdentifier — requires extended session + security unlocked AND the
/// component in ServiceMode; the write is transactional (journaled, roll-back on failure).</item>
/// <item>0x27 SecurityAccess — seed/key on levels 0x01/0x02; three consecutive failures
/// raise a tamper event (component locks). Constant-time key comparison.</item>
/// <item>0x19/0x02 — DTCs derived from latched safety and tamper events.</item>
/// <item>0x14 ClearDiagnosticInformation — refused (NRC 0x22) while CrashLatched or
/// TamperLocked: crash and tamper evidence is never wiped by a routine clear.</item>
/// </list>
/// </summary>
public sealed class SimulatedEcu : IDisposable
{
    public const ushort VinDataIdentifier = 0xF190;
    public const ushort NvramDataIdentifierBase = 0xFD00;
    public const int MaxSecurityFailures = 3;

    private readonly object _gate = new();
    private readonly ICanTransport _transport;
    private readonly IStateJournal _journal;
    private readonly uint _requestCanId;
    private readonly uint _responseCanId;
    private readonly ECDsa _componentKey;
    private readonly byte[] _securitySecret = RandomNumberGenerator.GetBytes(32);
    private readonly CancellationTokenSource _cts = new();
    private readonly CrashLatchManager _latchManager;

    private VehicleComponent _component;
    private Task? _listener;
    private bool _extendedSession;
    private bool _securityUnlocked;
    private byte[]? _pendingSeed;
    private int _securityFailures;

    private SimulatedEcu(VehicleComponent initial, ICanTransport ecuSideTransport, IStateJournal journal,
        uint requestCanId, uint responseCanId, Func<string, bool>? unlockCodeValidator)
    {
        _component = initial;
        _transport = ecuSideTransport;
        _journal = journal;
        _requestCanId = requestCanId;
        _responseCanId = responseCanId;
        _latchManager = new CrashLatchManager(unlockCodeValidator);
        _componentKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    }

    /// <summary>Current component aggregate (thread-safe read).</summary>
    public VehicleComponent Component
    {
        get { lock (_gate) return _component; }
    }

    /// <summary>Public key (SubjectPublicKeyInfo) to register with the gateway's pairing service.</summary>
    public byte[] ComponentPublicKeySpki => _componentKey.ExportSubjectPublicKeyInfo();

    /// <summary>Read-only view of the UDS diagnostic-session state (for dashboards and tests).</summary>
    public sealed record UdsSessionSnapshot(bool ExtendedSession, bool SecurityUnlocked, int ConsecutiveSecurityFailures);

    /// <summary>Thread-safe snapshot of the current UDS session/security state. Inspection only.</summary>
    public UdsSessionSnapshot GetUdsSessionSnapshot()
    {
        lock (_gate) return new UdsSessionSnapshot(_extendedSession, _securityUnlocked, _securityFailures);
    }

    /// <summary>
    /// Replays boot-time recovery against the live ECU: if the journal holds a backup
    /// from an interrupted operation, restores the pre-operation snapshot now. Returns
    /// the restored state, or null when nothing was pending.
    /// </summary>
    public VehicleComponent? RecoverPendingOperation()
    {
        lock (_gate)
        {
            if (_journal.TryGetPendingBackup() is null)
                return null;
            _component = ComponentOperationExecutor.Recover(_journal)!;
            return _component;
        }
    }

    /// <summary>Signs the pairing challenge exactly as a real component's secure element would.</summary>
    public byte[] SignPairingChallenge(PairingChallenge challenge) =>
        _componentKey.SignData(
            PairingService.BuildChallengeMessage(challenge.Vin, challenge.HardwareUid, challenge.Nonce),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);

    /// <summary>
    /// Creates an ECU for a fresh component, or — when the journal holds a pending backup
    /// from an interrupted operation — restores that pre-operation snapshot (power-loss
    /// recovery, the same path production boot code would take).
    /// </summary>
    public static SimulatedEcu Create(
        string componentId, string vin, string hardwareUid,
        ICanTransport ecuSideTransport, IStateJournal journal,
        uint requestCanId = 0x7E0, uint responseCanId = 0x7E8,
        Func<string, bool>? unlockCodeValidator = null)
    {
        var recovered = ComponentOperationExecutor.Recover(journal);
        var initial = recovered is not null && recovered.ComponentId == componentId
            ? recovered
            : VehicleComponent.CreateNew(componentId, vin, hardwareUid);
        return new SimulatedEcu(initial, ecuSideTransport, journal, requestCanId, responseCanId, unlockCodeValidator);
    }

    // ── Domain operations (compose the real state machine, latch manager and journal) ──

    /// <summary>Applies a successful pairing: Unpaired → Verified, certificate recorded. Transactional.</summary>
    public VehicleComponent MarkPaired(PairingCertificate certificate) =>
        Execute("pairing completed", c =>
            c.WithState(ComponentStateMachine.Transition(c.State, ComponentTrigger.PairingSucceeded))
             .WithPairingCertificateSerial(certificate.Serial));

    /// <summary>Records a pairing failure as tamper evidence; lockout engages the tamper lock.</summary>
    public VehicleComponent RecordPairingFailure(PairingResult result)
    {
        var tamper = new TamperEvent(
            TamperEventKind.InvalidPairingResponse, "pairing-service", DateTimeOffset.UtcNow,
            $"Pairing failed: {result.FailureReason} ({result.RemainingAttempts} attempts remaining).");

        var updated = ComponentOperationExecutor.Execute(
            Component, _journal, "pairing failure recorded",
            c => _latchManager.RecordTamperEvent(c, tamper));

        if (result.FailureReason == PairingFailureReason.LockedOut)
        {
            updated = Execute("pairing lockout", c =>
                c.WithState(ComponentStateMachine.Transition(c.State, ComponentTrigger.PairingAttemptsExhausted)));
        }

        return updated;
    }

    public VehicleComponent InjectSafetyEvent(SafetyEvent safetyEvent) =>
        Execute("safety event", c => _latchManager.RecordCrashSignal(c, safetyEvent));

    public VehicleComponent InjectTamperEvent(TamperEvent tamperEvent) =>
        Execute("tamper event", c => _latchManager.RecordTamperEvent(c, tamperEvent));

    public VehicleComponent ClearCrashFlags(SafetyVerificationReport verification, ServiceToken token) =>
        Execute("crash flags cleared", c => _latchManager.ClearCrashFlags(c, verification, token));

    public VehicleComponent UnlockTamper(string unlockCode, ServiceToken token, DateTimeOffset? nowUtc = null) =>
        Execute("tamper unlock", c => _latchManager.UnlockTamper(c, unlockCode, token, nowUtc));

    public VehicleComponent EnterServiceMode(ServiceToken token)
    {
        if (!ServiceTokenPolicy.Authorizes(token, Component.Vin, ServiceOperation.EnterServiceMode))
            throw new ServiceAuthorizationException("Token does not authorize EnterServiceMode for this VIN.");
        return Execute("service mode entered", c => c.WithState(
            ComponentStateMachine.Transition(c.State, ComponentTrigger.EnterServiceRequested)));
    }

    public VehicleComponent ExitServiceMode(ServiceToken token)
    {
        if (!ServiceTokenPolicy.Authorizes(token, Component.Vin, ServiceOperation.ExitServiceMode))
            throw new ServiceAuthorizationException("Token does not authorize ExitServiceMode for this VIN.");
        return Execute("service mode exited", c => c.WithState(
            ComponentStateMachine.Transition(c.State, ComponentTrigger.ExitServiceCommitted)));
    }

    /// <summary>
    /// Transactional NVRAM write: journaled snapshot first, then mutate; any failure
    /// rolls back to the pre-write configuration instead of leaving half-written data.
    /// </summary>
    public VehicleComponent WriteNvram(string key, string value) =>
        Execute($"NVRAM write {key}", c => c.WithConfiguration(key, value));

    private VehicleComponent Execute(string reason, Func<VehicleComponent, VehicleComponent> mutation)
    {
        lock (_gate)
        {
            _component = ComponentOperationExecutor.Execute(_component, _journal, reason, mutation);
            return _component;
        }
    }

    // ── UDS server ────────────────────────────────────────────────────────────────

    /// <summary>Starts the background UDS listener (idempotent).</summary>
    public void Start()
    {
        if (!_transport.IsConnected)
            _transport.Open();
        if (_listener is null)
        {
            _listener = Task.Run(() => ListenAsync(_cts.Token));
        }
    }

    private async Task ListenAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TufixCp.Domain.Diagnostics.CanFrame? frame;
            try
            {
                frame = await _transport.ReadAsync(TimeSpan.FromMilliseconds(100), ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (frame is null || frame.Id != _requestCanId)
                continue;

            ProcessRequestFrame(frame);
        }
    }

    private void ProcessRequestFrame(TufixCp.Domain.Diagnostics.CanFrame frame)
    {
        var data = frame.Data.Span;
        if (data.Length < 1)
            return;

        var request = ParseUdsRequest(data);
        if (request is null)
        {
            Respond(UdsNegativeResponseCode.ServiceNotSupported, (UdsServiceId)data[0], sub: null);
            return;
        }

        try
        {
            Handle(request);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            Respond(UdsNegativeResponseCode.GeneralReject, request.ServiceId, request.SubFunction);
        }
    }

    private void Handle(UdsRequest request)
    {
        switch (request.ServiceId)
        {
            case UdsServiceId.DiagnosticSessionControl:
                HandleSessionControl(request);
                break;
            case UdsServiceId.EcuReset:
                HandleEcuReset(request);
                break;
            case UdsServiceId.TesterPresent:
                RespondPositive(request.ServiceId, request.SubFunction);
                break;
            case UdsServiceId.ReadDtcInformation:
                HandleReadDtcs(request);
                break;
            case UdsServiceId.ClearDiagnosticInformation:
                HandleClearDtcs(request);
                break;
            case UdsServiceId.ReadDataByIdentifier:
                HandleReadDid(request);
                break;
            case UdsServiceId.WriteDataByIdentifier:
                HandleWriteDid(request);
                break;
            case UdsServiceId.SecurityAccess:
                HandleSecurityAccess(request);
                break;
            default:
                Respond(UdsNegativeResponseCode.ServiceNotSupported, request.ServiceId, request.SubFunction);
                break;
        }
    }

    private void HandleSessionControl(UdsRequest request)
    {
        var sub = request.SubFunction & 0x7F;
        switch (sub)
        {
            case 0x01: // defaultSession
                lock (_gate) { _extendedSession = false; _securityUnlocked = false; _pendingSeed = null; }
                RespondPositive(request.ServiceId, request.SubFunction);
                break;
            case 0x03: // extendedDiagnosticSession
                lock (_gate) _extendedSession = true;
                RespondPositive(request.ServiceId, request.SubFunction);
                break;
            default:
                Respond(UdsNegativeResponseCode.SubFunctionNotSupported, request.ServiceId, request.SubFunction);
                break;
        }
    }

    private void HandleEcuReset(UdsRequest request)
    {
        lock (_gate) { _extendedSession = false; _securityUnlocked = false; _pendingSeed = null; }
        RespondPositive(request.ServiceId, request.SubFunction);
    }

    private void HandleReadDtcs(UdsRequest request)
    {
        if ((request.SubFunction & 0x7F) != 0x02)
        {
            Respond(UdsNegativeResponseCode.SubFunctionNotSupported, request.ServiceId, request.SubFunction);
            return;
        }

        var c = Component;
        var entries = new List<byte>();
        foreach (var e in c.Latches.SafetyEvents)
        {
            var code = 0xB10000 | ((int)e.Kind << 8);
            entries.AddRange([(byte)(code >> 16), (byte)(code >> 8), (byte)code, (byte)(DtcStatus.Confirmed | DtcStatus.TestFailed)]);
        }
        foreach (var e in c.Latches.TamperEvents)
        {
            var code = 0xC20000 | ((int)e.Kind << 8);
            entries.AddRange([(byte)(code >> 16), (byte)(code >> 8), (byte)code, (byte)(DtcStatus.Confirmed | DtcStatus.TestFailed)]);
        }

        var payload = new List<byte> { request.SubFunction ?? 0x02, 0xFF, (byte)(c.Latches.SafetyEvents.Count + c.Latches.TamperEvents.Count) };
        payload.AddRange(entries);
        RespondPositive(request.ServiceId, request.SubFunction, payload.Skip(1).ToArray());
    }

    private void HandleClearDtcs(UdsRequest request)
    {
        var state = Component.State;
        if (state is ComponentState.CrashLatched or ComponentState.TamperLocked)
        {
            // Fail-safe: crash and tamper evidence is never wiped by a routine clear.
            Respond(UdsNegativeResponseCode.ConditionsNotCorrect, request.ServiceId, request.SubFunction);
            return;
        }

        RespondPositive(request.ServiceId, request.SubFunction);
    }

    private void HandleReadDid(UdsRequest request)
    {
        if (request.Payload.Length != 2)
        {
            Respond(UdsNegativeResponseCode.IncorrectMessageLengthOrInvalidFormat, request.ServiceId, request.SubFunction);
            return;
        }

        var did = (ushort)((request.Payload[0] << 8) | request.Payload[1]);
        byte[] value;
        lock (_gate)
        {
            if (did == VinDataIdentifier)
            {
                value = System.Text.Encoding.ASCII.GetBytes(_component.Vin);
            }
            else if (did >= NvramDataIdentifierBase)
            {
                var key = $"DID_{did:X4}";
                if (!_component.Configuration.TryGetValue(key, out var stored))
                {
                    Respond(UdsNegativeResponseCode.RequestOutOfRange, request.ServiceId, request.SubFunction);
                    return;
                }
                value = System.Text.Encoding.UTF8.GetBytes(stored);
            }
            else
            {
                Respond(UdsNegativeResponseCode.RequestOutOfRange, request.ServiceId, request.SubFunction);
                return;
            }
        }

        RespondPositive(request.ServiceId, request.SubFunction,
            [(byte)(did >> 8), (byte)(did & 0xFF), .. value]);
    }

    private void HandleWriteDid(UdsRequest request)
    {
        if (request.Payload.Length < 3)
        {
            Respond(UdsNegativeResponseCode.IncorrectMessageLengthOrInvalidFormat, request.ServiceId, request.SubFunction);
            return;
        }

        bool extended, unlocked;
        ComponentState state;
        lock (_gate)
        {
            extended = _extendedSession;
            unlocked = _securityUnlocked;
            state = _component.State;
        }

        if (!extended || state != ComponentState.ServiceMode)
        {
            // Configuration writes are only legitimate inside an authorized service session.
            Respond(UdsNegativeResponseCode.ConditionsNotCorrect, request.ServiceId, request.SubFunction);
            return;
        }

        if (!unlocked)
        {
            Respond(UdsNegativeResponseCode.SecurityAccessDenied, request.ServiceId, request.SubFunction);
            return;
        }

        var did = (ushort)((request.Payload[0] << 8) | request.Payload[1]);
        if (did < NvramDataIdentifierBase)
        {
            Respond(UdsNegativeResponseCode.RequestOutOfRange, request.ServiceId, request.SubFunction);
            return;
        }

        var value = System.Text.Encoding.UTF8.GetString(request.Payload[2..]);
        WriteNvram($"DID_{did:X4}", value);
        RespondPositive(request.ServiceId, request.SubFunction);
    }

    private void HandleSecurityAccess(UdsRequest request)
    {
        var level = (byte)((request.SubFunction ?? 0) & 0x7F);
        if (level is not (0x01 or 0x02))
        {
            Respond(UdsNegativeResponseCode.SubFunctionNotSupported, request.ServiceId, request.SubFunction);
            return;
        }

        lock (_gate)
        {
            if (level == 0x01)
            {
                _pendingSeed = RandomNumberGenerator.GetBytes(4);
                RespondPositive(request.ServiceId, request.SubFunction, [(byte)(level + 1), .. _pendingSeed]);
                return;
            }

            // level 0x02: send key
            if (_pendingSeed is null || request.Payload.Length < 4)
            {
                Respond(UdsNegativeResponseCode.RequestSequenceError, request.ServiceId, request.SubFunction);
                return;
            }

            var expected = SecurityAccessKey(_pendingSeed);
            var supplied = request.Payload[..4];
            var ok = supplied.Length == expected.Length &&
                     CryptographicOperations.FixedTimeEquals(expected, supplied);

            if (!ok)
            {
                _securityFailures++;
                _pendingSeed = null;
                if (_securityFailures >= MaxSecurityFailures)
                {
                    _securityFailures = 0;
                    _ = Execute("repeated security access failure", c => _latchManager.RecordTamperEvent(
                        c,
                        new TamperEvent(TamperEventKind.RepeatedSecurityAccessFailure, "uds-0x27",
                            DateTimeOffset.UtcNow, $"{MaxSecurityFailures} consecutive invalid keys")));
                }

                Respond(UdsNegativeResponseCode.InvalidKey, request.ServiceId, request.SubFunction);
                return;
            }

            _securityUnlocked = true;
            _securityFailures = 0;
            _pendingSeed = null;
            RespondPositive(request.ServiceId, request.SubFunction);
        }
    }

    private byte[] SecurityAccessKey(byte[] seed) => ComputeSecurityAccessKey(seed);

    /// <summary>
    /// The seed→key algorithm a diagnostic tool must implement to pass security access.
    /// On a real component this is the vendor's confidential algorithm; here it is public
    /// so tests and the simulator UI can perform legitimate authorized unlocks.
    /// </summary>
    public byte[] ComputeSecurityAccessKey(byte[] seed)
    {
        using var hmac = new HMACSHA256(_securitySecret);
        return hmac.ComputeHash(seed)[..8];
    }

    // ── Wire helpers ──────────────────────────────────────────────────────────────

    private static UdsRequest? ParseUdsRequest(ReadOnlySpan<byte> data)
    {
        if (!Enum.IsDefined(typeof(UdsServiceId), data[0]))
            return null;

        var service = (UdsServiceId)data[0];
        switch (service)
        {
            case UdsServiceId.DiagnosticSessionControl:
            case UdsServiceId.EcuReset:
            case UdsServiceId.TesterPresent:
            case UdsServiceId.SecurityAccess:
                return new UdsRequest(service, data.Length > 2 ? data[2..].ToArray() : [], SubFunction: data[1]);
            case UdsServiceId.ReadDtcInformation:
                return new UdsRequest(service, data.Length > 2 ? data[2..].ToArray() : [], SubFunction: data[1]);
            case UdsServiceId.ClearDiagnosticInformation:
                return new UdsRequest(service, data[1..Math.Min(4, data.Length)].ToArray());
            case UdsServiceId.ReadDataByIdentifier:
            case UdsServiceId.WriteDataByIdentifier:
                return new UdsRequest(service, data[1..].ToArray());
            case UdsServiceId.RoutineControl:
                return new UdsRequest(service, data.Length > 2 ? data[2..].ToArray() : [], SubFunction: data[1]);
            default:
                return null;
        }
    }

    private void RespondPositive(UdsServiceId service, byte? sub, byte[]? payload = null) =>
        Send((byte)((byte)service | 0x40), sub, payload);

    private void Respond(UdsNegativeResponseCode code, UdsServiceId service, byte? sub)
    {
        var data = new byte[] { 0x7F, (byte)service, (byte)code };
        _transport.SendAsync(new TufixCp.Domain.Diagnostics.CanFrame(_responseCanId, data)).Wait();
    }

    /// <summary>
    /// Sends a UDS response over ISO-TP (ISO 15765-2): single frame when it fits,
    /// otherwise a first frame + consecutive frames. In-memory flow control is
    /// unnecessary — the wire is synchronous — but the framing matches real buses.
    /// </summary>
    private void Send(byte firstByte, byte? sub, byte[]? payload)
    {
        var data = new List<byte> { firstByte };
        if (sub is { } s)
            data.Add(s);
        if (payload is not null)
            data.AddRange(payload);

        var bytes = data.ToArray();
        if (bytes.Length <= 7)
        {
            var sf = new byte[1 + bytes.Length];
            sf[0] = (byte)bytes.Length;
            bytes.CopyTo(sf, 1);
            _transport.SendAsync(new TufixCp.Domain.Diagnostics.CanFrame(_responseCanId, sf)).Wait();
            return;
        }

        // First frame: 12-bit length in low nibble + next byte, then 6 data bytes.
        var ff = new byte[8];
        ff[0] = (byte)(0x10 | ((bytes.Length >> 8) & 0x0F));
        ff[1] = (byte)(bytes.Length & 0xFF);
        Array.Copy(bytes, 0, ff, 2, 6);
        _transport.SendAsync(new TufixCp.Domain.Diagnostics.CanFrame(_responseCanId, ff)).Wait();

        var offset = 6;
        var sequence = 1;
        while (offset < bytes.Length)
        {
            var chunk = Math.Min(7, bytes.Length - offset);
            var cf = new byte[8];
            cf[0] = (byte)(0x20 | (sequence & 0x0F));
            Array.Copy(bytes, offset, cf, 1, chunk);
            _transport.SendAsync(new TufixCp.Domain.Diagnostics.CanFrame(_responseCanId, cf)).Wait();
            offset += chunk;
            sequence++;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _listener?.Wait(TimeSpan.FromSeconds(1)); } catch { /* listener ends on cancel */ }
        _cts.Dispose();
        _componentKey.Dispose();
        _transport.Dispose();
    }
}
