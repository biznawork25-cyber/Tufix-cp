namespace TufixCp.Domain.Diagnostics;

/// <summary>
/// Hardware-abstracted CAN transport. Implementations wrap peak-system adapters,
/// socketCAN, or an in-process simulator; the diagnostic layer only ever sees
/// <see cref="CanFrame"/>s with validated CRCs.
///
/// Contract: implementations must be safe for one caller at a time (the UDS client
/// serializes request/response cycles), and <see cref="ReadAsync"/> must return null
/// on timeout — never throw for an empty bus.
/// </summary>
public interface ICanTransport : IDisposable
{
    bool IsConnected { get; }

    void Open();

    void Close();

    /// <summary>Sends a frame. Throws if the transport is not open.</summary>
    Task SendAsync(CanFrame frame, CancellationToken cancellationToken = default);

    /// <summary>
    /// Waits up to <paramref name="timeout"/> for the next inbound frame.
    /// Returns null on timeout.
    /// </summary>
    Task<CanFrame?> ReadAsync(TimeSpan timeout, CancellationToken cancellationToken = default);
}
