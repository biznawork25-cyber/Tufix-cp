using TufixCp.Domain.Diagnostics;
using TufixCp.Domain.Simulation;
using Xunit;

namespace TufixCp.Domain.Tests;

/// <summary>
/// CRC-framed wire format, the in-memory CAN bus with fault injection, and
/// UDS client timeout behavior.
/// </summary>
public class CanTransportAndUdsTests : IDisposable
{
    private readonly (FakeCanTransport A, FakeCanTransport B) _link;

    public CanTransportAndUdsTests()
    {
        _link = FakeCanBus.CreateLink();
        _link.A.Open();
        _link.B.Open();
    }

    public void Dispose()
    {
        _link.A.Dispose();
        _link.B.Dispose();
    }

    // ── CanFrame wire format & CRC ────────────────────────────────────────────────

    [Fact]
    public void FrameWireRoundTripPreservesData()
    {
        var frame = new CanFrame(0x7E8, new byte[] { 0x62, 0xF1, 0x90, 0x31, 0x48, 0x47 });
        var wire = frame.ToWireBytes();

        Assert.True(CanFrame.TryParse(wire, out var parsed, out var error));
        Assert.Null(error);
        Assert.Equal(frame.Id, parsed.Id);
        Assert.True(frame.Data.Span.SequenceEqual(parsed.Data.Span));
    }

    [Fact]
    public void CorruptedFrameIsRejectedByCrc()
    {
        var wire = new CanFrame(0x7E0, new byte[] { 0x10, 0x03 }).ToWireBytes();
        wire[2] ^= 0xFF; // flip a data bit in transit

        Assert.False(CanFrame.TryParse(wire, out _, out var error));
        Assert.NotNull(error);
        Assert.Contains("CRC", error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TruncatedFrameIsRejected()
    {
        var wire = new CanFrame(0x7E0, new byte[] { 0x10, 0x03 }).ToWireBytes();
        Assert.False(CanFrame.TryParse(wire[..6], out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void FrameRejectsMoreThanEightDataBytes()
    {
        Assert.Throws<ArgumentException>(() => new CanFrame(0x7E0, new byte[9]));
    }

    // ── FakeCanBus link ───────────────────────────────────────────────────────────

    [Fact]
    public async Task FramesSentByOneEndpointArriveAtTheOther()
    {
        var frame = new CanFrame(0x7E0, new byte[] { 0x22, 0xF1, 0x90 });
        await _link.A.SendAsync(frame);

        var received = await _link.B.ReadAsync(TimeSpan.FromSeconds(2));
        Assert.NotNull(received);
        Assert.Equal(frame.Id, received!.Id);
        Assert.True(frame.Data.Span.SequenceEqual(received.Data.Span));

        // The sending endpoint does NOT hear its own frames.
        var nothing = await _link.A.ReadAsync(TimeSpan.FromMilliseconds(30));
        Assert.Null(nothing);
    }

    [Fact]
    public async Task ReadAsyncReturnsNullOnTimeout_NeverThrows()
    {
        var start = DateTimeOffset.UtcNow;
        var result = await _link.A.ReadAsync(TimeSpan.FromMilliseconds(50));
        Assert.Null(result);
        Assert.True(DateTimeOffset.UtcNow - start >= TimeSpan.FromMilliseconds(40));
    }

    [Fact]
    public async Task OutboundLatencyDelaysDelivery()
    {
        _link.A.OutboundLatency = TimeSpan.FromMilliseconds(80);
        await _link.A.SendAsync(new CanFrame(0x7E0, new byte[] { 0x3E, 0x00 }));

        // Not delivered immediately.
        var early = await _link.B.ReadAsync(TimeSpan.FromMilliseconds(20));
        Assert.Null(early);

        // Delivered once latency elapses.
        var late = await _link.B.ReadAsync(TimeSpan.FromSeconds(2));
        Assert.NotNull(late);
    }

    [Fact]
    public async Task DroppedOutboundFrameNeverArrives()
    {
        _link.A.DropNextOutbound();
        await _link.A.SendAsync(new CanFrame(0x7E0, new byte[] { 0x3E, 0x00 }));

        // A subsequent frame still gets through; the dropped one is gone forever.
        var next = await _link.B.ReadAsync(TimeSpan.FromMilliseconds(50));
        Assert.Null(next);

        await _link.A.SendAsync(new CanFrame(0x7E0, new byte[] { 0x3E, 0x01 }));
        var received = await _link.B.ReadAsync(TimeSpan.FromSeconds(2));
        Assert.NotNull(received);
        Assert.Equal(0x01, received!.Data.Span[1]);
    }

    [Fact]
    public async Task DroppedInboundFrameNeverArrives()
    {
        _link.B.DropNextInbound();
        await _link.A.SendAsync(new CanFrame(0x7E0, new byte[] { 0x11, 0x01 }));

        var received = await _link.B.ReadAsync(TimeSpan.FromMilliseconds(50));
        Assert.Null(received);
    }

    [Fact]
    public async Task BusOffBlocksSendsUntilRecovered()
    {
        _link.A.GoBusOff();
        Assert.False(_link.A.IsConnected);
        await Assert.ThrowsAsync<UdsException>(() => _link.A.SendAsync(new CanFrame(0x7E0, new byte[] { 0x11 })));

        _link.A.Recover();
        Assert.True(_link.A.IsConnected);
        await _link.A.SendAsync(new CanFrame(0x7E0, new byte[] { 0x11 }));
        var received = await _link.B.ReadAsync(TimeSpan.FromSeconds(2));
        Assert.NotNull(received);
    }

    [Fact]
    public async Task CorruptedIncomingFramesAreDiscardedByTheController()
    {
        // CRC-invalid bytes on the wire: a real CAN controller drops them, so the
        // endpoint must never deliver them — request loss degrades into a timeout.
        _link.A.InjectCorruptedIncoming(0x00, 0x01, 0x02, 0x03);
        var result = await _link.A.ReadAsync(TimeSpan.FromMilliseconds(60));
        Assert.Null(result);
    }

    [Fact]
    public async Task ClosedTransportRefusesToSend()
    {
        _link.A.Close();
        await Assert.ThrowsAsync<UdsException>(() => _link.A.SendAsync(new CanFrame(0x7E0, new byte[] { 0x11 })));
    }

    // ── UDS client timeout behavior ───────────────────────────────────────────────

    [Fact]
    public async Task UdsClientTimesOutCleanlyWhenTheBusIsSilent()
    {
        var client = new UdsClient(_link.A, requestCanId: 0x7E0, responseCanId: 0x7E8);
        var start = DateTimeOffset.UtcNow;

        var ex = await Assert.ThrowsAsync<UdsTimeoutException>(() =>
            client.SendRequestAsync(new UdsRequest(UdsServiceId.TesterPresent, [], SubFunction: 0x00), TimeSpan.FromMilliseconds(80)));

        Assert.True(ex.Waited <= TimeSpan.FromMilliseconds(500));
        Assert.True(DateTimeOffset.UtcNow - start >= TimeSpan.FromMilliseconds(60));
    }

    [Fact]
    public async Task UdsClientSkipsBackgroundTrafficAndFindsItsResponse()
    {
        // Background chatter on other CAN ids must not confuse the client.
        await _link.B.SendAsync(new CanFrame(0x123, new byte[] { 0xFF }));

        var ecuTask = Task.Run(async () =>
        {
            var request = await _link.B.ReadAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(request);
            await Task.Delay(20);
            await _link.B.SendAsync(new CanFrame(0x123, new byte[] { 0xAA })); // more chatter
            await _link.B.SendAsync(new CanFrame(0x7E8, new byte[] { 0x7E, 0x00 })); // the real response
            // Pump B's outbound queue so the response is delivered to A's inbound.
            await _link.B.ReadAsync(TimeSpan.FromMilliseconds(100));
        });

        var client = new UdsClient(_link.A, requestCanId: 0x7E0, responseCanId: 0x7E8);
        var response = await client.SendRequestAsync(
            new UdsRequest(UdsServiceId.TesterPresent, [], SubFunction: 0x00), TimeSpan.FromSeconds(5));

        Assert.True(response.IsPositive);
        Assert.Equal(UdsServiceId.TesterPresent, response.ServiceId);
        await ecuTask;
    }

    [Fact]
    public async Task UdsClientThrowsOnNegativeResponseWithNrc()
    {
        var responder = Task.Run(async () =>
        {
            var request = await _link.B.ReadAsync(TimeSpan.FromSeconds(2));
            Assert.NotNull(request);
            await _link.B.SendAsync(new CanFrame(0x7E8, new byte[] { 0x7F, request!.Data.Span[0], 0x22 }));
            // Pump B's outbound queue so the negative response is delivered to A's inbound.
            await _link.B.ReadAsync(TimeSpan.FromMilliseconds(100));
        });

        var client = new UdsClient(_link.A, requestCanId: 0x7E0, responseCanId: 0x7E8);
        var ex = await Assert.ThrowsAsync<UdsNegativeResponseException>(() =>
            client.ClearDtcsAsync());

        Assert.Equal(UdsNegativeResponseCode.ConditionsNotCorrect, ex.NegativeCode);
        await responder;
    }

    [Fact]
    public async Task UdsClientRequiresOpenTransport()
    {
        _link.A.Close();
        var client = new UdsClient(_link.A, 0x7E0, 0x7E8);
        await Assert.ThrowsAsync<UdsException>(() =>
            client.SendRequestAsync(new UdsRequest(UdsServiceId.TesterPresent, [], SubFunction: 0x00)));
    }
}
