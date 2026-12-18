using TufixCp.Domain.Components;
using Xunit;

namespace TufixCp.Domain.Tests;

/// <summary>
/// Transactional writes: snapshots before mutations, rollback on failure or timeout,
/// and power-loss recovery that restores a clean pre-operation state instead of
/// wiping downstream modules.
/// </summary>
public class TransactionRollbackTests
{
    private static VehicleComponent Component(string id = "COMP-1") =>
        VehicleComponent.CreateNew(id, "1HGCM82633A004352", "HW-UID-0001");

    // ── ComponentTransaction ──────────────────────────────────────────────────────

    [Fact]
    public void BeginRecordsBackupBeforeAnyMutation()
    {
        var journal = new InMemoryStateJournal();
        var component = Component();

        using var tx = ComponentTransaction.Begin(component, journal, reason: "test");
        var backup = journal.TryGetPendingBackup();
        Assert.NotNull(backup);
        Assert.Equal(component, backup!.Snapshot);
        Assert.Equal(component.ComponentId, backup.ComponentId);
    }

    [Fact]
    public void CommitPublishesStagedStateAndClearsBackup()
    {
        var journal = new InMemoryStateJournal();
        var component = Component();

        using var tx = ComponentTransaction.Begin(component, journal);
        tx.Stage(component.WithPairingCertificateSerial("CERT-42"));
        var committed = tx.Commit();

        Assert.Equal("CERT-42", committed.PairingCertificateSerial);
        Assert.Null(journal.TryGetPendingBackup());
    }

    [Fact]
    public void DisposeWithoutCommitDiscardsStagedState()
    {
        var journal = new InMemoryStateJournal();
        var component = Component();

        var tx = ComponentTransaction.Begin(component, journal);
        tx.Stage(component.WithPairingCertificateSerial("CERT-42"));
        tx.Dispose();

        Assert.Null(journal.TryGetPendingBackup());
        Assert.Equal(ComponentState.Unpaired, component.State); // original untouched
    }

    [Fact]
    public void RollbackReturnsOriginalAndClearsBackup()
    {
        var journal = new InMemoryStateJournal();
        var component = Component();

        using var tx = ComponentTransaction.Begin(component, journal);
        tx.Stage(component.WithPairingCertificateSerial("CERT-42"));
        var rolledBack = tx.Rollback("sequence error");

        Assert.Equal(component, rolledBack);
        Assert.Null(journal.TryGetPendingBackup());
    }

    [Fact]
    public void CommitAfterDeadlineTimesOutAndRollsBack()
    {
        var journal = new InMemoryStateJournal();
        var component = Component();

        using var tx = ComponentTransaction.Begin(component, journal, timeout: TimeSpan.FromMilliseconds(10));
        tx.Stage(component.WithPairingCertificateSerial("CERT-42"));
        Thread.Sleep(50);

        Assert.Throws<ComponentTransactionTimeoutException>(() => tx.Commit());
        Assert.Null(journal.TryGetPendingBackup()); // rolled back before throwing
        Assert.Equal(component, tx.Original);
    }

    [Fact]
    public void CannotStageForDifferentComponent()
    {
        var journal = new InMemoryStateJournal();
        using var tx = ComponentTransaction.Begin(Component("COMP-1"), journal);
        Assert.Throws<ArgumentException>(() => tx.Stage(Component("COMP-2")));
    }

    // ── ComponentOperationExecutor ────────────────────────────────────────────────

    [Fact]
    public void ExecutorAppliesSuccessfulMutation()
    {
        var journal = new InMemoryStateJournal();
        var component = Component();

        var updated = ComponentOperationExecutor.Execute(
            component, journal, "pair",
            c => c.WithState(ComponentStateMachine.Transition(c.State, ComponentTrigger.PairingSucceeded)));

        Assert.Equal(ComponentState.Verified, updated.State);
        Assert.Null(journal.TryGetPendingBackup());
    }

    [Fact]
    public void ExecutorRollsBackOnMidWriteFailure()
    {
        var journal = new InMemoryStateJournal();
        var component = Component();

        var ex = Assert.Throws<ComponentOperationException>(() =>
            ComponentOperationExecutor.Execute(component, journal, "mid-write failure", c =>
            {
                // Halfway through the sequence the operation blows up.
                _ = c.WithState(ComponentState.Verified);
                throw new InvalidOperationException("simulated mid-write failure");
            }));

        Assert.Contains("mid-write failure", ex.Message);
        Assert.Null(journal.TryGetPendingBackup());
        // Component state is exactly where it was — no partial state, no wipe.
        Assert.Equal(ComponentState.Unpaired, component.State);
    }

    [Fact]
    public void ExecutorRollsBackWhenStateMachineRefuses()
    {
        var journal = new InMemoryStateJournal();
        var component = Component(); // Unpaired — cannot clear crash flags

        Assert.Throws<ComponentOperationException>(() =>
            ComponentOperationExecutor.Execute(component, journal, "invalid sequence",
                c => c.WithState(ComponentStateMachine.Transition(c.State, ComponentTrigger.SafetyFlagsCleared))));

        Assert.Null(journal.TryGetPendingBackup());
        Assert.Equal(ComponentState.Unpaired, component.State);
    }

    // ── Power-loss recovery ───────────────────────────────────────────────────────

    [Fact]
    public void RecoverRestoresPendingSnapshotAndClearsJournal()
    {
        var journal = new InMemoryStateJournal();
        var component = Component();

        // Simulate: an operation began (backup recorded), then power was lost.
        var tx = ComponentTransaction.Begin(component, journal, reason: "nvram write");
        tx.Stage(component.WithPairingCertificateSerial("CERT-42"));
        // No commit, no dispose — the process "died" here.

        var recovered = ComponentOperationExecutor.Recover(journal);
        Assert.NotNull(recovered);
        Assert.Equal(component, recovered);
        Assert.Null(journal.TryGetPendingBackup()); // cleared after recovery

        // Recovering again is a no-op.
        Assert.Null(ComponentOperationExecutor.Recover(journal));
    }

    [Fact]
    public void RecoverWithCleanJournalReturnsNull()
    {
        var journal = new InMemoryStateJournal();
        Assert.Null(ComponentOperationExecutor.Recover(journal));
    }

    // ── FileStateJournal (durable) ────────────────────────────────────────────────

    [Fact]
    public void FileJournalSurvivesReinstatiation_PowerLossRecovery()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tufix-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var component = Component();

            var journal = new FileStateJournal(directory, component.ComponentId);
            {
                var tx = ComponentTransaction.Begin(component, journal, reason: "interrupted write");
                tx.Stage(component.WithPairingCertificateSerial("CERT-42"));
                // "Power loss": no commit, journal instance abandoned.
            }

            // A fresh journal (as after reboot) must still see the pending backup.
            var fresh = new FileStateJournal(directory, component.ComponentId);
            var recovered = ComponentOperationExecutor.Recover(fresh);
            Assert.NotNull(recovered);
            // JSON round-trips IReadOnlyList as List, so compare by value, not record equality.
            Assert.Equal(component.ComponentId, recovered!.ComponentId);
            Assert.Equal(component.State, recovered.State);
            Assert.Equal(component.PairingCertificateSerial, recovered.PairingCertificateSerial);
            Assert.Equal(component.Configuration, recovered.Configuration);
            Assert.Null(fresh.TryGetPendingBackup());
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FileJournalClearRemovesDocument()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tufix-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var component = Component();
            var journal = new FileStateJournal(directory, component.ComponentId);
            var tx = ComponentTransaction.Begin(component, journal);
            tx.Stage(component.WithPairingCertificateSerial("CERT-42"));
            tx.Commit();
            Assert.Null(journal.TryGetPendingBackup());
            Assert.False(File.Exists(journal.FilePath));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void FileJournalIgnoresForeignTransactions()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tufix-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var component = Component();
            var journal = new FileStateJournal(directory, component.ComponentId);
            var tx = ComponentTransaction.Begin(component, journal);
            journal.Clear("some-other-transaction");
            Assert.NotNull(journal.TryGetPendingBackup());
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }
}
