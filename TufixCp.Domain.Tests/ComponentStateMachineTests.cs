using TufixCp.Domain.Components;
using Xunit;

namespace TufixCp.Domain.Tests;

/// <summary>
/// Exhaustively verifies the fail-safe transition table: every (state, trigger) pair
/// is either a known transition with the exact table outcome, or is refused.
/// </summary>
public class ComponentStateMachineTests
{
    public static TheoryData<ComponentState, ComponentTrigger> AllCombinations()
    {
        var data = new TheoryData<ComponentState, ComponentTrigger>();
        foreach (var state in Enum.GetValues<ComponentState>())
            foreach (var trigger in Enum.GetValues<ComponentTrigger>())
                data.Add(state, trigger);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllCombinations))]
    public void EveryStateTriggerPairMatchesTheTable(ComponentState from, ComponentTrigger trigger)
    {
        var known = ComponentStateMachine.KnownTransitions
            .Any(t => t.From == from && t.Trigger == trigger);

        Assert.Equal(known, ComponentStateMachine.CanTransition(from, trigger));

        var allowed = ComponentStateMachine.TryGetNext(from, trigger, out var next);
        Assert.Equal(known, allowed);

        if (known)
        {
            var result = ComponentStateMachine.Transition(from, trigger);
            Assert.Equal(next, result);
        }
        else
        {
            Assert.Throws<ComponentTransitionException>(() => ComponentStateMachine.Transition(from, trigger));
        }
    }

    [Fact]
    public void NothingEverTransitionsBackToUnpaired_NoDestructiveWipe()
    {
        Assert.All(ComponentStateMachine.KnownTransitions,
            t => Assert.NotEqual(ComponentState.Unpaired, t.To));
    }

    [Fact]
    public void CrashFlagsClearOnlyFromCrashLatched()
    {
        Assert.All(ComponentStateMachine.KnownTransitions
                .Where(t => t.Trigger == ComponentTrigger.SafetyFlagsCleared),
            t => Assert.Equal(ComponentState.CrashLatched, t.From));
    }

    [Fact]
    public void TamperUnlockOnlyFromTamperLocked()
    {
        Assert.All(ComponentStateMachine.KnownTransitions
                .Where(t => t.Trigger == ComponentTrigger.TamperUnlockAuthorized),
            t => Assert.Equal(ComponentState.TamperLocked, t.From));
    }

    [Fact]
    public void CrashAndTamperSignalsLatchFromBothHealthyStates()
    {
        foreach (var healthy in new[] { ComponentState.Verified, ComponentState.ServiceMode })
        {
            Assert.True(ComponentStateMachine.CanTransition(healthy, ComponentTrigger.CrashSignalDetected));
            Assert.True(ComponentStateMachine.CanTransition(healthy, ComponentTrigger.TamperDetected));
        }
    }

    [Fact]
    public void UnpairedComponentCannotEnterServiceOrClearCrash()
    {
        Assert.False(ComponentStateMachine.CanTransition(ComponentState.Unpaired, ComponentTrigger.EnterServiceRequested));
        Assert.False(ComponentStateMachine.CanTransition(ComponentState.Unpaired, ComponentTrigger.SafetyFlagsCleared));
        Assert.False(ComponentStateMachine.CanTransition(ComponentState.Unpaired, ComponentTrigger.ExitServiceCommitted));
    }

    [Fact]
    public void TransitionExceptionCarriesContext()
    {
        var ex = Assert.Throws<ComponentTransitionException>(
            () => ComponentStateMachine.Transition(ComponentState.CrashLatched, ComponentTrigger.EnterServiceRequested));
        Assert.Equal(ComponentState.CrashLatched, ex.Current);
        Assert.Equal(ComponentTrigger.EnterServiceRequested, ex.Trigger);
    }
}
