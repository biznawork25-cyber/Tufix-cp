using System.Collections.Concurrent;
using TufixCp.Domain.Diagnostics;

namespace TufixCp.Domain.Simulation;

/// <summary>
/// In-memory, thread-safe CAN bus linking exactly two endpoints (tester and ECU),
/// with deterministic fault injection:
/// <list type="bullet">
/// <item><see cref="FakeCanTransport.DropNextOutbound"/> / <c>DropNextInbound</c> — the next
/// frame in that direction vanishes (frame-drop simulation for timeout tests).</item>
/// <item><c>OutboundLatency</c> / <c>InboundLatency</c> — delivery delay.</item>
/// <item><c>GoBusOff</c> / <c>Recover</c> — bus-off error state: sends fail and nothing is
/// delivered until the controller is explicitly reset.</item>
/// <item><c>InjectIncoming</c> — push raw background bus traffic toward an endpoint.</item>
/// <item><c>InjectCorruptedIncoming</c> — push wire-corrupted bytes; a real controller
/// discards CRC-invalid frames, so these are never delivered (request loss → timeout).</item>
/// </list>
/// Frames travel as CRC-framed <see cref="CanFrame"/> wire bytes, exactly as on real wire.
/// Swapping this class for a physical adapter requires zero changes above <see cref="ICanTransport"/>.
/// </summary>
public sealed class FakeCanBus
{
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromMilliseconds(5);

    private FakeCanBus() { }

    /// <summary>Creates a connected endpoint pair. Frames sent by one arrive at the other.</summary>
    public static (FakeCanTransport EndpointA, FakeCanTransport EndpointB) CreateLink(
        TimeSpan? pollInterval = null)
    {
        var wire = new Wire(pollInterval ?? DefaultPollInterval);
        var a = new FakeCanTransport(wire, isEndpointA: true);
        var b = new FakeCanTransport(wire, isEndpointA: false);
        wire.Attach(a, b);
        return (a, b);
    }

    internal sealed class Wire
    {
        public readonly ConcurrentQueue<PendingFrame> AtoB = new();
        public readonly ConcurrentQueue<PendingFrame> BtoA = new();
        public readonly TimeSpan PollInterval;

        private FakeCanTransport? _a;
        private FakeCanTransport? _b;

        public Wire(TimeSpan pollInterval) => PollInterval = pollInterval;

        public void Attach(FakeCanTransport a, FakeCanTransport b) { _a = a; _b = b; }

        public FakeCanTransport Peer(FakeCanTransport sender)
        {
            if (ReferenceEquals(sender, _a)) return _b!;
            if (ReferenceEquals(sender, _b)) return _a!;
            throw new InvalidOperationException("Transport is not attached to this bus.");
        }
    }

    internal readonly struct PendingFrame
    {
        public PendingFrame(DateTimeOffset deliverAtUtc, byte[] bytes)
        {
            DeliverAtUtc = deliverAtUtc;
            Bytes = bytes;
        }

        public DateTimeOffset DeliverAtUtc { get; }
        public byte[] Bytes { get; }
    }
}

/// <summary>One endpoint of a <see cref="FakeCanBus"/>. Each side pumps its own outbound
/// queue toward the peer whenever it reads, which mirrors a real node's controller work.</summary>
public sealed class FakeCanTransport : ICanTransport
{
    private readonly FakeCanBus.Wire _wire;
    private readonly bool _isEndpointA;
    private readonly object _gate = new();
    private bool _open;
    private bool _busOff;
    private bool _dropNextOutbound;
    private bool _dropNextInbound;

    internal FakeCanTransport(FakeCanBus.Wire wire, bool isEndpointA)
    {
        _wire = wire;
        _isEndpointA = isEndpointA;
    }

    private ConcurrentQueue<FakeCanBus.PendingFrame> OutboundQueue => _isEndpointA ? _wire.AtoB : _wire.BtoA;
    private ConcurrentQueue<FakeCanBus.PendingFrame> InboundQueue => _isEndpointA ? _wire.BtoA : _wire.AtoB;

    public TimeSpan OutboundLatency { get; set; } = TimeSpan.Zero;
    public TimeSpan InboundLatency { get; set; } = TimeSpan.Zero;

    public bool IsConnected
    {
        get { lock (_gate) return _open && !_busOff; }
    }

    public void Open() { lock (_gate) _open = true; }
    public void Close() { lock (_gate) _open = false; }

    /// <summary>Enters the bus-off error state: sends fail and no frames are delivered.</summary>
    public void GoBusOff() { lock (_gate) _busOff = true; }

    /// <summary>Leaves the bus-off error state (controller reset).</summary>
    public void Recover() { lock (_gate) _busOff = false; }

    /// <summary>Causes the next frame this endpoint sends to vanish (never delivered).</summary>
    public void DropNextOutbound() { lock (_gate) _dropNextOutbound = true; }

    /// <summary>Causes the next frame addressed to this endpoint to vanish before delivery.</summary>
    public void DropNextInbound() { lock (_gate) _dropNextInbound = true; }

    public Task SendAsync(CanFrame frame, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (!_open)
                throw new UdsException("CAN transport is not open.");
            if (_busOff)
                throw new UdsException("Bus-off: the CAN controller cannot transmit.");
        }

        bool drop;
        lock (_gate)
        {
            drop = _dropNextOutbound;
            _dropNextOutbound = false;
        }

        if (drop)
            return Task.CompletedTask; // frame vanishes on the wire

        OutboundQueue.Enqueue(new FakeCanBus.PendingFrame(DateTimeOffset.UtcNow + OutboundLatency, frame.ToWireBytes()));
        return Task.CompletedTask;
    }

    public async Task<CanFrame?> ReadAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (true)
        {
            // Deadline first: a read that expires returns null (never throws for an
            // empty bus), even if the caller's linked timeout token fired first.
            if (DateTimeOffset.UtcNow >= deadline)
                return null;

            if (!_busOff)
            {
                PumpOutbound();
                TryDeliverOneInbound();
            }

            if (InboundQueue.TryPeek(out var ready) && ready.DeliverAtUtc <= DateTimeOffset.UtcNow && !_busOff)
            {
                InboundQueue.TryDequeue(out ready);
                return CanFrame.TryParse(ready.Bytes, out var frame, out _)
                    ? frame
                    : null; // corrupted frame: controller discards it silently
            }

            try
            {
                await Task.Delay(_wire.PollInterval, cancellationToken);
            }
            catch (OperationCanceledException) when (DateTimeOffset.UtcNow >= deadline)
            {
                return null; // the timeout token fired — degrade to a clean null
            }
            // Cancellation of the caller's own token still propagates.
        }
    }

    private void PumpOutbound()
    {
        while (OutboundQueue.TryPeek(out var outbound) && outbound.DeliverAtUtc <= DateTimeOffset.UtcNow)
        {
            OutboundQueue.TryDequeue(out outbound);
            _wire.Peer(this).DeliverInbound(outbound.Bytes);
        }
    }

    private void TryDeliverOneInbound()
    {
        bool drop;
        lock (_gate)
        {
            drop = _dropNextInbound;
            _dropNextInbound = false;
        }

        // Drop flag discards exactly one due inbound frame (controller-level loss).
        if (drop && InboundQueue.TryPeek(out var pending) && pending.DeliverAtUtc <= DateTimeOffset.UtcNow)
        {
            InboundQueue.TryDequeue(out _);
        }
    }

    private void DeliverInbound(byte[] wireBytes) =>
        InboundQueue.Enqueue(new FakeCanBus.PendingFrame(DateTimeOffset.UtcNow + InboundLatency, wireBytes));

    /// <summary>Pushes background bus traffic toward this endpoint's receive queue.</summary>
    public void InjectIncoming(CanFrame frame) => DeliverInbound(frame.ToWireBytes());

    /// <summary>
    /// Pushes deliberately corrupted wire bytes toward this endpoint. A real controller
    /// discards CRC-invalid frames, so these are never delivered — useful to prove that
    /// request loss degrades into a clean UDS timeout rather than bad data.
    /// </summary>
    public void InjectCorruptedIncoming(params byte[] wireBytes) =>
        InboundQueue.Enqueue(new FakeCanBus.PendingFrame(DateTimeOffset.UtcNow, wireBytes));

    public void Dispose() => Close();
}
