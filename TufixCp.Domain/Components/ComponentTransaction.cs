namespace TufixCp.Domain.Components;

/// <summary>
/// A pre-write snapshot of one component, persisted through <see cref="IStateJournal"/>
/// before any mutation so that power loss, timeout, or sequence error rolls back to a
/// known-good configuration instead of wiping downstream modules.
/// </summary>
public sealed record ComponentBackup(
    string TransactionId,
    string ComponentId,
    VehicleComponent Snapshot,
    string Reason,
    DateTimeOffset CreatedAtUtc);

/// <summary>
/// Persistence contract for operation backups. Production would use a durable file
/// journal; tests use <see cref="InMemoryStateJournal"/>. Recovery semantics: a backup
/// recorded but never cleared means "an operation was interrupted" — restore it on boot.
/// </summary>
public interface IStateJournal
{
    void RecordBackup(ComponentBackup backup);
    ComponentBackup? TryGetPendingBackup();
    void Clear(string transactionId);
}

/// <summary>In-memory journal for unit tests and simulation.</summary>
public sealed class InMemoryStateJournal : IStateJournal
{
    private readonly object _gate = new();
    private ComponentBackup? _pending;

    public void RecordBackup(ComponentBackup backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        lock (_gate) _pending = backup;
    }

    public ComponentBackup? TryGetPendingBackup()
    {
        lock (_gate) return _pending;
    }

    public void Clear(string transactionId)
    {
        lock (_gate)
        {
            if (_pending?.TransactionId == transactionId)
                _pending = null;
        }
    }
}

/// <summary>Raised when a transactional component operation fails and was rolled back.</summary>
public sealed class ComponentOperationException(string reason, Exception? inner = null)
    : InvalidOperationException($"Component operation '{reason}' failed and was rolled back to the last snapshot.", inner);

/// <summary>Raised when a transaction exceeds its deadline; the transaction has already been rolled back.</summary>
public sealed class ComponentTransactionTimeoutException(string transactionId)
    : InvalidOperationException($"Transaction '{transactionId}' exceeded its deadline and was rolled back.");

/// <summary>
/// Transactional write scope over an immutable <see cref="VehicleComponent"/>.
/// <list type="bullet">
/// <item>Begin records a backup into the journal (visible to power-loss recovery).</item>
/// <item>Stage accumulates the proposed next state.</item>
/// <item>Commit publishes the staged state and clears the backup — refuses after the deadline.</item>
/// <item>Rollback / Dispose-without-commit / timeout all discard staged state and clear the backup.</item>
/// </list>
/// </summary>
public sealed class ComponentTransaction : IDisposable
{
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    private readonly IStateJournal _journal;
    private readonly DateTimeOffset _deadlineUtc;
    private VehicleComponent? _staged;
    private bool _completed;

    private ComponentTransaction(string transactionId, VehicleComponent original, IStateJournal journal, DateTimeOffset deadlineUtc, string reason)
    {
        TransactionId = transactionId;
        Original = original;
        Reason = reason;
        _journal = journal;
        _deadlineUtc = deadlineUtc;
    }

    public string TransactionId { get; }
    public string Reason { get; }
    public VehicleComponent Original { get; }

    /// <summary>The staged state, or the original if nothing staged yet.</summary>
    public VehicleComponent Current => _staged ?? Original;

    public static ComponentTransaction Begin(VehicleComponent current, IStateJournal journal, TimeSpan? timeout = null, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(journal);

        var id = Guid.NewGuid().ToString("N");
        var tx = new ComponentTransaction(
            id, current, journal,
            DateTimeOffset.UtcNow + (timeout ?? DefaultTimeout),
            reason ?? "unspecified");

        // Persist BEFORE anything changes: this is the power-loss recovery anchor.
        journal.RecordBackup(new ComponentBackup(id, current.ComponentId, current, tx.Reason, DateTimeOffset.UtcNow));
        return tx;
    }

    public void Stage(VehicleComponent next)
    {
        ThrowIfCompleted();
        ArgumentNullException.ThrowIfNull(next);
        if (next.ComponentId != Original.ComponentId)
            throw new ArgumentException("Cannot stage a state for a different component id.", nameof(next));
        _staged = next;
    }

    /// <summary>Commits the staged state. Throws (after rolling back) once the deadline has passed.</summary>
    public VehicleComponent Commit()
    {
        ThrowIfCompleted();
        if (_staged is null)
            throw new InvalidOperationException($"Transaction '{TransactionId}' has no staged changes to commit.");

        if (DateTimeOffset.UtcNow > _deadlineUtc)
        {
            Rollback("deadline exceeded");
            throw new ComponentTransactionTimeoutException(TransactionId);
        }

        _completed = true;
        _journal.Clear(TransactionId);
        return _staged;
    }

    /// <summary>Discards staged state and returns the original snapshot.</summary>
    public VehicleComponent Rollback(string? reason = null)
    {
        var original = Original;
        _completed = true;
        _staged = null;
        _journal.Clear(TransactionId);
        return original;
    }

    public void Dispose()
    {
        if (_completed)
            return;
        _completed = true;
        _staged = null;
        _journal.Clear(TransactionId);
    }

    private void ThrowIfCompleted() => ObjectDisposedException.ThrowIf(_completed, this);
}

/// <summary>
/// Entry point for transactional component operations, plus recovery of
/// operations interrupted by power loss.
/// </summary>
public static class ComponentOperationExecutor
{
    /// <summary>
    /// Runs a mutation transactionally: snapshot → mutate → commit. Any exception
    /// (state machine refusal, validation failure, timeout) rolls back to the snapshot
    /// and surfaces as <see cref="ComponentOperationException"/>.
    /// </summary>
    public static VehicleComponent Execute(
        VehicleComponent current,
        IStateJournal journal,
        string reason,
        Func<VehicleComponent, VehicleComponent> mutation,
        TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(mutation);

        var tx = ComponentTransaction.Begin(current, journal, timeout, reason);
        try
        {
            tx.Stage(mutation(tx.Current));
            return tx.Commit();
        }
        catch (ComponentTransactionTimeoutException)
        {
            throw; // Commit already rolled back before throwing.
        }
        catch (Exception ex)
        {
            tx.Rollback(reason);
            throw new ComponentOperationException(reason, ex);
        }
        finally
        {
            tx.Dispose();
        }
    }

    /// <summary>
    /// On boot after power loss: restores the pre-operation snapshot of any interrupted
    /// operation and clears it from the journal. Returns null when nothing is pending.
    /// </summary>
    public static VehicleComponent? Recover(IStateJournal journal)
    {
        var backup = journal.TryGetPendingBackup();
        if (backup is null)
            return null;
        journal.Clear(backup.TransactionId);
        return backup.Snapshot;
    }
}
