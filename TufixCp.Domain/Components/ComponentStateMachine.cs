using System.Text.Json.Serialization;

namespace TufixCp.Domain.Components;

/// <summary>
/// Lifecycle states of a protected vehicle component.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ComponentState
{
    /// <summary>No valid pairing certificate; component will not operate in the vehicle.</summary>
    Unpaired,

    /// <summary>Paired and healthy; normal operation.</summary>
    Verified,

    /// <summary>Hard safety cutoff latched (crash signal, HV disconnect). Anti-theft functions stay intact; clearing requires a completed safety verification.</summary>
    CrashLatched,

    /// <summary>Authorized service session in progress; configuration writes allowed only under a valid service token.</summary>
    ServiceMode,

    /// <summary>Anti-theft tamper lock engaged. Requires an explicit Admin unlock; never auto-wipes or bricks the module.</summary>
    TamperLocked
}

/// <summary>
/// Events that drive component lifecycle transitions.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ComponentTrigger
{
    PairingSucceeded,
    PairingAttemptsExhausted,
    EnterServiceRequested,
    ExitServiceCommitted,
    CrashSignalDetected,
    TamperDetected,
    SafetyFlagsCleared,
    TamperUnlockAuthorized
}

/// <summary>
/// Raised when a transition is not permitted by the fail-safe transition table.
/// </summary>
public sealed class ComponentTransitionException(ComponentState current, ComponentTrigger trigger)
    : InvalidOperationException($"Transition '{trigger}' is not permitted from state '{current}'. Blocked by the fail-safe transition table.")
{
    public ComponentState Current { get; } = current;
    public ComponentTrigger Trigger { get; } = trigger;
}

/// <summary>
/// The single source of truth for lifecycle transitions. Safety-first rules:
/// <list type="bullet">
/// <item>Crash latches and tamper locks may never be bypassed or wiped remotely.</item>
/// <item>CrashLatched requires a completed safety verification before it releases.</item>
/// <item>TamperLocked requires an explicit Admin unlock with cooldown.</item>
/// <item>Nothing transitions back to Unpaired automatically — there is no destructive anti-theft wipe.</item>
/// </list>
/// </summary>
public static class ComponentStateMachine
{
    private static readonly Dictionary<(ComponentState From, ComponentTrigger Trigger), ComponentState> Transitions = new()
    {
        // Unpaired
        [(ComponentState.Unpaired, ComponentTrigger.PairingSucceeded)] = ComponentState.Verified,
        [(ComponentState.Unpaired, ComponentTrigger.PairingAttemptsExhausted)] = ComponentState.TamperLocked,
        [(ComponentState.Unpaired, ComponentTrigger.TamperDetected)] = ComponentState.TamperLocked,

        // Verified
        [(ComponentState.Verified, ComponentTrigger.EnterServiceRequested)] = ComponentState.ServiceMode,
        [(ComponentState.Verified, ComponentTrigger.CrashSignalDetected)] = ComponentState.CrashLatched,
        [(ComponentState.Verified, ComponentTrigger.TamperDetected)] = ComponentState.TamperLocked,

        // ServiceMode
        [(ComponentState.ServiceMode, ComponentTrigger.ExitServiceCommitted)] = ComponentState.Verified,
        [(ComponentState.ServiceMode, ComponentTrigger.CrashSignalDetected)] = ComponentState.CrashLatched,
        [(ComponentState.ServiceMode, ComponentTrigger.TamperDetected)] = ComponentState.TamperLocked,

        // CrashLatched
        [(ComponentState.CrashLatched, ComponentTrigger.SafetyFlagsCleared)] = ComponentState.Verified,

        // TamperLocked
        [(ComponentState.TamperLocked, ComponentTrigger.TamperUnlockAuthorized)] = ComponentState.Verified,
    };

    /// <summary>All legal transitions, for documentation and test enumeration.</summary>
    public static IReadOnlyCollection<(ComponentState From, ComponentTrigger Trigger, ComponentState To)> KnownTransitions { get; } =
        Transitions.Select(kv => (kv.Key.From, kv.Key.Trigger, kv.Value)).ToArray();

    public static bool TryGetNext(ComponentState from, ComponentTrigger trigger, out ComponentState to) =>
        Transitions.TryGetValue((from, trigger), out to);

    public static bool CanTransition(ComponentState from, ComponentTrigger trigger) =>
        Transitions.ContainsKey((from, trigger));

    /// <summary>Applies a transition or throws <see cref="ComponentTransitionException"/>.</summary>
    public static ComponentState Transition(ComponentState from, ComponentTrigger trigger)
    {
        if (!Transitions.TryGetValue((from, trigger), out var to))
            throw new ComponentTransitionException(from, trigger);
        return to;
    }
}
