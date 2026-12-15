using System.Text.Json.Serialization;

namespace TufixCp.Domain.Latches;

// ── Hard safety events ────────────────────────────────────────────────────────
// These latch a CrashLatched state. They are NEVER cleared by anti-theft logic —
// only by an authorized diagnostic routine after a completed safety verification.

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SafetyEventKind
{
    CrashSignal,
    AirbagDeployment,
    HighVoltageDisconnect,
    ServiceBatteryDisconnect,
    WheelSpeedFault
}

public sealed record SafetyEvent(SafetyEventKind Kind, string SourceEcu, DateTimeOffset OccurredAtUtc, string Details);

// ── Anti-theft tamper events ─────────────────────────────────────────────────
// These latch a TamperLocked state. Independent from safety cutoffs by design:
// a thief triggering tamper logic must not also mask or clear crash data,
// and a crash must never be "explained away" as tampering.

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TamperEventKind
{
    InvalidPairingResponse,
    ReplayedChallenge,
    UnauthorizedDiagnosticSession,
    InvalidServiceToken,
    RepeatedSecurityAccessFailure,
    TamperUnlockFailure
}

public sealed record TamperEvent(TamperEventKind Kind, string Source, DateTimeOffset OccurredAtUtc, string Details);

/// <summary>
/// Evidence that a qualified diagnostic routine verified the vehicle is safe before
/// crash flags may be cleared. All three checks must pass.
/// </summary>
public sealed record SafetyVerificationReport(
    bool HighVoltageIsolationVerified,
    bool NoActiveCrashSignals,
    bool PostCrashSelfTestPassed,
    string VerifiedByUserId,
    DateTimeOffset VerifiedAtUtc)
{
    public bool IsComplete => HighVoltageIsolationVerified && NoActiveCrashSignals && PostCrashSelfTestPassed;
}

/// <summary>Per-component latch state, carried inside the immutable component aggregate.</summary>
public sealed record ComponentLatches(
    IReadOnlyList<SafetyEvent> SafetyEvents,
    IReadOnlyList<TamperEvent> TamperEvents,
    int ConsecutiveTamperAttempts)
{
    public static ComponentLatches Empty { get; } =
        new(Array.Empty<SafetyEvent>(), Array.Empty<TamperEvent>(), 0);

    public ComponentLatches WithSafetyEvent(SafetyEvent safetyEvent) =>
        new(SafetyEvents.Append(safetyEvent).ToArray(), TamperEvents, ConsecutiveTamperAttempts);

    public ComponentLatches WithTamperEvent(TamperEvent tamperEvent) =>
        new(SafetyEvents, TamperEvents.Append(tamperEvent).ToArray(), ConsecutiveTamperAttempts + 1);

    /// <summary>Safety events are resolved only by an authorized clear — never by timeout.</summary>
    public ComponentLatches ClearedSafetyEvents() =>
        new(Array.Empty<SafetyEvent>(), TamperEvents, ConsecutiveTamperAttempts);

    public ComponentLatches ResetTamperCounter() =>
        new(SafetyEvents, TamperEvents, 0);

    public DateTimeOffset? LastSafetyEventAtUtc =>
        SafetyEvents.Count == 0 ? null : SafetyEvents.Max(e => e.OccurredAtUtc);

    public DateTimeOffset? LastTamperEventAtUtc =>
        TamperEvents.Count == 0 ? null : TamperEvents.Max(e => e.OccurredAtUtc);
}

public sealed class SafetyVerificationException(string message) : InvalidOperationException(message);

/// <summary>Raised when a service token lacks the role/operation for the requested action.</summary>
public sealed class ServiceAuthorizationException(string message) : UnauthorizedAccessException(message);

/// <summary>Raised while the exponential tamper-unlock cooldown is still active.</summary>
public sealed class TamperCooldownException(TimeSpan remaining)
    : InvalidOperationException($"Tamper unlock cooldown active; retry in {remaining.TotalSeconds:F0} seconds.")
{
    public TimeSpan Remaining { get; } = remaining;
}
