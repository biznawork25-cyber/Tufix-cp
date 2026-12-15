using System.Security.Cryptography;
using System.Text;
using TufixCp.Domain.Components;
using TufixCp.Domain.Tokens;

namespace TufixCp.Domain.Latches;

/// <summary>
/// Separates hard safety cutoffs from anti-theft tamper events:
/// <list type="bullet">
/// <item><see cref="RecordCrashSignal"/> / <see cref="RecordTamperEvent"/> latch the
/// corresponding state and are recorded as evidence, never silently discarded.</item>
/// <item><see cref="ClearCrashFlags"/> requires a complete <see cref="SafetyVerificationReport"/>
/// AND a MasterTech-or-above service token scoped to the component's VIN.</item>
/// <item><see cref="UnlockTamper"/> requires an Admin token plus the vehicle unlock code,
/// with an exponential cooldown between attempts (capped at one hour).</item>
/// </list>
/// Neither path ever wipes configuration or bricks the module — the pre-operation
/// snapshot from the transaction layer is always the recovery target.
/// </summary>
public sealed class CrashLatchManager(Func<string, bool>? unlockCodeValidator = null)
{
    // No validator configured → every unlock attempt fails safely.
    private readonly Func<string, bool> _unlockCodeValidator = unlockCodeValidator ?? (_ => false);

    public VehicleComponent RecordCrashSignal(VehicleComponent component, SafetyEvent safetyEvent)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(safetyEvent);

        var updated = component.WithLatches(component.Latches.WithSafetyEvent(safetyEvent));
        if (component.State is ComponentState.Verified or ComponentState.ServiceMode)
            updated = updated.WithState(ComponentStateMachine.Transition(component.State, ComponentTrigger.CrashSignalDetected));
        return updated;
    }

    public VehicleComponent RecordTamperEvent(VehicleComponent component, TamperEvent tamperEvent)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(tamperEvent);

        var updated = component.WithLatches(component.Latches.WithTamperEvent(tamperEvent));
        if (ComponentStateMachine.CanTransition(component.State, ComponentTrigger.TamperDetected))
            updated = updated.WithState(ComponentStateMachine.Transition(component.State, ComponentTrigger.TamperDetected));
        return updated;
    }

    /// <summary>Clears crash flags only after independent safety verification and authorization.</summary>
    public VehicleComponent ClearCrashFlags(VehicleComponent component, SafetyVerificationReport verification, ServiceToken token)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(verification);
        ArgumentNullException.ThrowIfNull(token);

        if (component.State != ComponentState.CrashLatched)
            throw new InvalidOperationException("Component is not crash-latched; there are no crash flags to clear.");

        if (!verification.IsComplete)
            throw new SafetyVerificationException(
                "Safety verification incomplete: HV isolation, crash-signal and post-crash self-test must all pass before flags can be cleared.");

        if (!ServiceTokenPolicy.Authorizes(token, component.Vin, ServiceOperation.ClearCrashFlags))
            throw new ServiceAuthorizationException(
                "Service token does not authorize ClearCrashFlags for this VIN at MasterTech role or above.");

        // A fresh safety event after the report was produced invalidates the report.
        if (component.Latches.LastSafetyEventAtUtc is { } at && at > verification.VerifiedAtUtc)
            throw new SafetyVerificationException(
                "A safety event occurred after the verification report was produced; re-run diagnostics and produce a fresh report.");

        return component
            .WithLatches(component.Latches.ClearedSafetyEvents())
            .WithState(ComponentStateMachine.Transition(component.State, ComponentTrigger.SafetyFlagsCleared));
    }

    /// <summary>Admin-only tamper unlock with exponential cooldown and evidence on failure.</summary>
    public VehicleComponent UnlockTamper(VehicleComponent component, string unlockCode, ServiceToken token, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(component);
        ArgumentNullException.ThrowIfNull(token);

        if (component.State != ComponentState.TamperLocked)
            throw new InvalidOperationException("Component is not tamper-locked; nothing to unlock.");

        if (!ServiceTokenPolicy.Authorizes(token, component.Vin, ServiceOperation.UnlockTamper))
            throw new ServiceAuthorizationException(
                "Service token does not authorize UnlockTamper for this VIN at Admin role.");

        var now = nowUtc ?? DateTimeOffset.UtcNow;

        // Exponential cooldown between attempts: 2^n seconds, capped at one hour.
        var attempts = component.Latches.ConsecutiveTamperAttempts;
        var cooldown = TimeSpan.FromSeconds(Math.Min(Math.Pow(2, Math.Min(attempts, 12)), 3600));
        if (component.Latches.LastTamperEventAtUtc is { } lastTamper && lastTamper + cooldown > now)
        {
            throw new TamperCooldownException((lastTamper + cooldown) - now);
        }

        if (!_unlockCodeValidator(unlockCode ?? string.Empty))
        {
            return component.WithLatches(component.Latches.WithTamperEvent(
                new TamperEvent(TamperEventKind.TamperUnlockFailure, "gateway", now, "Invalid tamper unlock code")));
        }

        return component
            .WithLatches(component.Latches.ResetTamperCounter())
            .WithState(ComponentStateMachine.Transition(component.State, ComponentTrigger.TamperUnlockAuthorized));
    }

    /// <summary>Builds a constant-time unlock-code validator over SHA-256 digests.</summary>
    public static Func<string, bool> CreateSha256UnlockCodeValidator(string expectedUnlockCode)
    {
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(expectedUnlockCode));
        return candidate =>
        {
            if (string.IsNullOrEmpty(candidate) || candidate.Length > 128)
                return false;
            var actual = SHA256.HashData(Encoding.UTF8.GetBytes(candidate));
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        };
    }
}
