using System.Security.Cryptography;
using System.Text;
using TufixCp.Domain.Components;
using TufixCp.Domain.Diagnostics;
using TufixCp.Domain.Latches;
using TufixCp.Domain.Pairing;
using TufixCp.Domain.Security;
using TufixCp.Domain.Simulation;
using TufixCp.Domain.Tokens;
using Xunit;

namespace TufixCp.Domain.Tests;

/// <summary>
/// End-to-end flows against the simulated ECU over the fake CAN bus: pairing,
/// security access, service-mode NVRAM writes, crash evidence preservation,
/// tamper lockout, and power-loss recovery.
/// </summary>
public class SimulatedEcuEndToEndTests : IDisposable
{
    private const string Vin = "1HGCM82633A004352";
    private const string HardwareUid = "HW-UID-E2E-1";

    private readonly FakeCanTransport _tester;
    private readonly SimulatedEcu _ecu;
    private readonly UdsClient _client;
    private readonly GatewayKeyRing _gateway;
    private readonly FileStateJournal _journal;
    private readonly string _journalDirectory;

    public SimulatedEcuEndToEndTests()
    {
        _journalDirectory = Path.Combine(Path.GetTempPath(), "tufix-tests", Guid.NewGuid().ToString("N"));
        var link = FakeCanBus.CreateLink();
        _tester = link.EndpointA;
        _tester.Open(); // the tester side must be on-bus before the UDS client can transmit
        _journal = new FileStateJournal(_journalDirectory, "COMP-E2E");
        _ecu = SimulatedEcu.Create("COMP-E2E", Vin, HardwareUid, link.EndpointB, _journal,
            unlockCodeValidator: SimulatedEcuEndToEndTests.UnlockCodeValidator);
        _ecu.Start();
        _client = new UdsClient(_tester, requestCanId: 0x7E0, responseCanId: 0x7E8);
        _gateway = GatewayKeyRing.CreateNew();
    }

    public void Dispose()
    {
        _client.Dispose();
        _ecu.Dispose();
        _tester.Dispose();
        _gateway.Dispose();
        if (Directory.Exists(_journalDirectory))
            Directory.Delete(_journalDirectory, recursive: true);
    }

    private PairingService NewPairingService() => new(_gateway, new Dictionary<string, string>
    {
        [HardwareUid] = Convert.ToBase64String(_ecu.ComponentPublicKeySpki)
    });

    /// <summary>The simulation's tamper unlock code (what an Admin would hold).</summary>
    public const string UnlockCode = "SIM-UNLOCK-271828";

    private static readonly Func<string, bool> UnlockCodeValidator =
        CrashLatchManager.CreateSha256UnlockCodeValidator(UnlockCode);

    /// <summary>Runs the full domain pairing handshake and transitions to Verified.</summary>
    private void Pair()
    {
        var pairing = NewPairingService();
        var challenge = pairing.BeginPairing(Vin, HardwareUid);
        var result = pairing.CompletePairing(challenge, _ecu.SignPairingChallenge(challenge));
        Assert.True(result.Succeeded);
        _ecu.MarkPaired(result.Certificate!);
    }

    private ServiceToken Token(ServiceRole role, ServiceOperation ops)
    {
        var envelope = new ServiceTokenIssuer(_gateway).Issue(role, Vin, ops, TimeSpan.FromMinutes(10), "tests");
        var validator = new ServiceTokenValidator(_gateway);
        var result = validator.Validate(envelope.Encode());
        Assert.True(result.IsValid, $"test token should validate ({result.Reason})");
        return result.Token!;
    }

    private async Task EnterServiceModeAndUnlock()
    {
        // Unpaired → Verified via domain pairing, then into service mode.
        var pairing = NewPairingService();
        var challenge = pairing.BeginPairing(Vin, HardwareUid);
        var result = pairing.CompletePairing(challenge, _ecu.SignPairingChallenge(challenge));
        Assert.True(result.Succeeded);
        _ecu.MarkPaired(result.Certificate!);
        Assert.Equal(ComponentState.Verified, _ecu.Component.State);

        _ecu.EnterServiceMode(Token(ServiceRole.Technician, ServiceOperation.EnterServiceMode));
        Assert.Equal(ComponentState.ServiceMode, _ecu.Component.State);

        var session = await _client.SendRequestAsync(
            new UdsRequest(UdsServiceId.DiagnosticSessionControl, [], SubFunction: 0x03), TimeSpan.FromSeconds(5));
        Assert.True(session.IsPositive);

        var seedResponse = await _client.SendRequestAsync(
            new UdsRequest(UdsServiceId.SecurityAccess, [], SubFunction: 0x01), TimeSpan.FromSeconds(5));
        Assert.True(seedResponse.IsPositive);
        var seed = seedResponse.Payload[1..5]; // [level(02), seed(4)]
        var key = _ecu.ComputeSecurityAccessKey(seed);
        var keyResponse = await _client.SendRequestAsync(
            new UdsRequest(UdsServiceId.SecurityAccess, key, SubFunction: 0x02), TimeSpan.FromSeconds(5));
        Assert.True(keyResponse.IsPositive);
    }

    // ── Identity & pairing ────────────────────────────────────────────────────────

    [Fact]
    public async Task VinIsReadableOverUdsBeforePairing()
    {
        var vin = await _client.ReadDataByIdentifierAsync(0xF190, default);
        Assert.Equal(Vin, Encoding.ASCII.GetString(vin));
    }

    [Fact]
    public async Task FullPairingFlowTransitionsUnpairedToVerified()
    {
        var pairing = NewPairingService();
        var challenge = pairing.BeginPairing(Vin, HardwareUid);
        var result = pairing.CompletePairing(challenge, _ecu.SignPairingChallenge(challenge));

        Assert.True(result.Succeeded);
        _ecu.MarkPaired(result.Certificate!);

        var component = _ecu.Component;
        Assert.Equal(ComponentState.Verified, component.State);
        Assert.NotNull(component.PairingCertificateSerial);
        Assert.True(pairing.VerifyCertificate(result.Certificate!));
    }

    [Fact]
    public async Task EcuSignatureIsAcceptableToAnIndependentGateway()
    {
        // The ECU signs with its own key; a gateway that registered that public key
        // must accept the signature — nothing is shared beyond the SPKI.
        var pairing = NewPairingService();
        var challenge = pairing.BeginPairing(Vin, HardwareUid);
        var signature = _ecu.SignPairingChallenge(challenge);

        Assert.True(_gateway.VerifyData(
            PairingService.BuildChallengeMessage(Vin, HardwareUid, challenge.Nonce), signature));
        var result = pairing.CompletePairing(challenge, signature);
        Assert.True(result.Succeeded);
    }

    // ── NVRAM / service mode ──────────────────────────────────────────────────────

    [Fact]
    public async Task WriteDataIdentifierIsRefusedOutsideServiceMode()
    {
        var response = await _client.SendRequestAsync(
            new UdsRequest(UdsServiceId.WriteDataByIdentifier, [0xFD, 0x01, (byte)'x']), TimeSpan.FromSeconds(5));
        Assert.False(response.IsPositive);
        Assert.Equal(UdsNegativeResponseCode.ConditionsNotCorrect, response.NegativeCode);
    }

    [Fact]
    public async Task WriteDataIdentifierIsRefusedWithoutSecurityUnlock()
    {
        // Service mode but no 0x27 handshake → security access denied.
        var pairing = NewPairingService();
        var challenge = pairing.BeginPairing(Vin, HardwareUid);
        _ecu.MarkPaired(pairing.CompletePairing(challenge, _ecu.SignPairingChallenge(challenge)).Certificate!);
        _ecu.EnterServiceMode(Token(ServiceRole.Technician, ServiceOperation.EnterServiceMode));
        await _client.SendRequestAsync(new UdsRequest(UdsServiceId.DiagnosticSessionControl, [], SubFunction: 0x03), TimeSpan.FromSeconds(5));

        var response = await _client.SendRequestAsync(
            new UdsRequest(UdsServiceId.WriteDataByIdentifier, [0xFD, 0x01, (byte)'x']), TimeSpan.FromSeconds(5));
        Assert.False(response.IsPositive);
        Assert.Equal(UdsNegativeResponseCode.SecurityAccessDenied, response.NegativeCode);
    }

    [Fact]
    public async Task AuthorizedNvramWriteRoundTripsOverTheBus()
    {
        await EnterServiceModeAndUnlock();

        var write = await _client.SendRequestAsync(
            new UdsRequest(UdsServiceId.WriteDataByIdentifier,
                [0xFD, 0x01, .. Encoding.UTF8.GetBytes("calibration-v2")]), TimeSpan.FromSeconds(5));
        Assert.True(write.IsPositive);

        var read = await _client.ReadDataByIdentifierAsync(0xFD01, default);
        Assert.Equal("calibration-v2", Encoding.UTF8.GetString(read));
    }

    [Fact]
    public async Task ServiceModeExitRequiresTokenAndReturnsToVerified()
    {
        await EnterServiceModeAndUnlock();

        var ex = Assert.Throws<ServiceAuthorizationException>(() =>
            _ecu.ExitServiceMode(Token(ServiceRole.Technician, ServiceOperation.ReadDiagnostics)));
        Assert.Contains("ExitServiceMode", ex.Message);

        _ecu.ExitServiceMode(Token(ServiceRole.Technician, ServiceOperation.ExitServiceMode));
        Assert.Equal(ComponentState.Verified, _ecu.Component.State);
    }

    // ── Crash latch & evidence preservation ───────────────────────────────────────

    [Fact]
    public async Task CrashSignalLatchesAndIsVisibleAsDtc()
    {
        await EnterServiceModeAndUnlock();
        _ecu.InjectSafetyEvent(new SafetyEvent(
            SafetyEventKind.AirbagDeployment, "airbag-ecu", DateTimeOffset.UtcNow, "simulated deployment"));

        Assert.Equal(ComponentState.CrashLatched, _ecu.Component.State);

        var dtcs = await _client.ReadDtcsAsync(default);
        var expected = 0xB10000u | ((uint)SafetyEventKind.AirbagDeployment << 8);
        Assert.Contains(dtcs, d => d.Code == expected);
    }

    [Fact]
    public async Task ClearDtcIsRefusedWhileCrashLatched_EvidenceIsNeverWiped()
    {
        Pair();
        _ecu.InjectSafetyEvent(new SafetyEvent(
            SafetyEventKind.CrashSignal, "safety-ecu", DateTimeOffset.UtcNow, "simulated crash"));
        Assert.Equal(ComponentState.CrashLatched, _ecu.Component.State);

        var ex = await Assert.ThrowsAsync<UdsNegativeResponseException>(() => _client.ClearDtcsAsync(default));
        Assert.Equal(UdsNegativeResponseCode.ConditionsNotCorrect, ex.NegativeCode);
        Assert.NotEmpty(_ecu.Component.Latches.SafetyEvents);
    }

    [Fact]
    public async Task ClearCrashRequiresCompleteVerificationAndMasterTechToken()
    {
        Pair();
        _ecu.InjectSafetyEvent(new SafetyEvent(
            SafetyEventKind.CrashSignal, "safety-ecu", DateTimeOffset.UtcNow, "simulated crash"));

        // Incomplete verification is refused.
        var incomplete = new SafetyVerificationReport(true, false, false, "tests", DateTimeOffset.UtcNow);
        Assert.Throws<SafetyVerificationException>(() =>
            _ecu.ClearCrashFlags(incomplete, Token(ServiceRole.MasterTech, ServiceOperation.ClearCrashFlags)));

        // Complete verification but a technician token is refused.
        var complete = new SafetyVerificationReport(true, true, true, "tests", DateTimeOffset.UtcNow);
        Assert.Throws<ServiceAuthorizationException>(() =>
            _ecu.ClearCrashFlags(complete, Token(ServiceRole.Technician, ServiceOperation.ClearCrashFlags)));

        // MasterTech + complete verification → back to Verified, safety evidence cleared.
        _ecu.ClearCrashFlags(complete, Token(ServiceRole.MasterTech, ServiceOperation.ClearCrashFlags));
        Assert.Equal(ComponentState.Verified, _ecu.Component.State);
        Assert.Empty(_ecu.Component.Latches.SafetyEvents);

        // And once cleared, a routine DTC clear is permitted again.
        await _client.ClearDtcsAsync(default);
    }

    // ── Security access tamper lockout ────────────────────────────────────────────

    [Fact]
    public async Task RepeatedSecurityAccessFailuresEngageTamperLock()
    {
        var pairing = NewPairingService();
        var challenge = pairing.BeginPairing(Vin, HardwareUid);
        _ecu.MarkPaired(pairing.CompletePairing(challenge, _ecu.SignPairingChallenge(challenge)).Certificate!);

        for (var i = 0; i < SimulatedEcu.MaxSecurityFailures; i++)
        {
            var seed = await _client.SendRequestAsync(
                new UdsRequest(UdsServiceId.SecurityAccess, [], SubFunction: 0x01), TimeSpan.FromSeconds(5));
            Assert.True(seed.IsPositive);
            var wrongKeyResponse = await _client.SendRequestAsync(
                new UdsRequest(UdsServiceId.SecurityAccess, [0, 0, 0, 0], SubFunction: 0x02), TimeSpan.FromSeconds(5));
            Assert.False(wrongKeyResponse.IsPositive);
            Assert.Equal(UdsNegativeResponseCode.InvalidKey, wrongKeyResponse.NegativeCode);
        }

        Assert.Equal(ComponentState.TamperLocked, _ecu.Component.State);
        Assert.Contains(_ecu.Component.Latches.TamperEvents,
            e => e.Kind == TamperEventKind.RepeatedSecurityAccessFailure);
    }

    [Fact]
    public async Task TamperUnlockRequiresAdminTokenAndCorrectCode()
    {
        var tamperTime = DateTimeOffset.UtcNow;
        _ecu.InjectTamperEvent(new TamperEvent(
            TamperEventKind.UnauthorizedDiagnosticSession, "tests", tamperTime, "simulated tamper"));
        Assert.Equal(ComponentState.TamperLocked, _ecu.Component.State);

        // Technician token is refused outright — unlock is Admin-only.
        Assert.Throws<ServiceAuthorizationException>(() =>
            _ecu.UnlockTamper(UnlockCode, Token(ServiceRole.Technician, ServiceOperation.ReadDiagnostics)));

        // Wrong code (after the 2^1s cooldown) records evidence but does not unlock.
        var wrongCodeAttempt = tamperTime.AddSeconds(3);
        _ecu.UnlockTamper("wrong-code", Token(ServiceRole.Admin, ServiceOperation.UnlockTamper), wrongCodeAttempt);
        Assert.Equal(ComponentState.TamperLocked, _ecu.Component.State);
        Assert.Contains(_ecu.Component.Latches.TamperEvents, e => e.Kind == TamperEventKind.TamperUnlockFailure);

        // Correct code after the (now 4s) cooldown unlocks — no wipe, back to Verified.
        _ecu.UnlockTamper(UnlockCode, Token(ServiceRole.Admin, ServiceOperation.UnlockTamper), tamperTime.AddSeconds(10));
        Assert.Equal(ComponentState.Verified, _ecu.Component.State);
    }

    [Fact]
    public async Task TamperUnlockCooldownIsExponentialAndEnforced()
    {
        var tamperTime = DateTimeOffset.UtcNow;
        _ecu.InjectTamperEvent(new TamperEvent(
            TamperEventKind.InvalidServiceToken, "tests", tamperTime, "simulated tamper"));

        // Cooldown of 2^1 = 2s after the first tamper event: an immediate attempt throws.
        var ex = Assert.Throws<TamperCooldownException>(() =>
            _ecu.UnlockTamper(UnlockCode, Token(ServiceRole.Admin, ServiceOperation.UnlockTamper), tamperTime.AddMilliseconds(100)));
        Assert.True(ex.Remaining > TimeSpan.Zero);
        Assert.Equal(ComponentState.TamperLocked, _ecu.Component.State);
    }

    // ── Power-loss recovery ───────────────────────────────────────────────────────

    [Fact]
    public void InterruptedOperationIsRecoveredOnBoot()
    {
        // "Write" a configuration through the ECU so the journal is exercised cleanly.
        _ecu.WriteNvram("DID_FD01", "before-crash");
        Assert.Equal("before-crash", _ecu.Component.Configuration["DID_FD01"]);

        // Simulate an interrupted operation: backup recorded, process died before commit.
        var interrupted = _ecu.Component;
        var proposed = interrupted.WithConfiguration("DID_FD01", "half-written");
        _journal.RecordBackup(new ComponentBackup(
            "tx-power-loss", interrupted.ComponentId, interrupted, "nvram write", DateTimeOffset.UtcNow));
        _ = proposed; // staged state lost with the "power"

        // Boot: a fresh ECU on the same journal restores the pre-operation snapshot.
        var link = FakeCanBus.CreateLink();
        using var rebootedEcu = SimulatedEcu.Create("COMP-E2E", Vin, HardwareUid, link.EndpointB, _journal);
        Assert.Equal("before-crash", rebootedEcu.Component.Configuration["DID_FD01"]);
        Assert.Null(_journal.TryGetPendingBackup());
    }

    [Fact]
    public void TransactionalWriteRollsBackOnFailureLeavingNvramIntact()
    {
        var before = _ecu.Component;
        Assert.Throws<ComponentOperationException>(() =>
            ComponentOperationExecutor.Execute(before, _journal, "bad nvram write", c =>
            {
                _ = c.WithConfiguration("DID_FD01", "partial");
                throw new InvalidOperationException("write failed midway");
            }));

        Assert.Equal(before, _ecu.Component);
        Assert.Null(_journal.TryGetPendingBackup());
    }
}
