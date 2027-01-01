namespace TufixCp.Domain.Diagnostics;

/// <summary>
/// UDS client over any <see cref="ICanTransport"/>. Handles CRC-framed transport,
/// frame timeouts, and positive/negative response parsing. Works unchanged against
/// physical CAN hardware or the (pending) in-process ECU simulator.
/// </summary>
public sealed class UdsClient : IUdsDiagnosticService
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

    private readonly ICanTransport _transport;
    private readonly uint _requestCanId;
    private readonly uint _responseCanId;
    private readonly bool _ownsTransport;

    public UdsClient(ICanTransport transport, uint requestCanId, uint responseCanId, bool ownsTransport = false)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _requestCanId = requestCanId;
        _responseCanId = responseCanId;
        _ownsTransport = ownsTransport;
    }

    public async Task<UdsResponse> SendRequestAsync(UdsRequest request, TimeSpan? timeout = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!_transport.IsConnected)
            throw new UdsException("CAN transport is not open; call Open() first.");

        var wire = request.ToWireBytes();
        if (wire.Length > CanFrame.MaxDataLength)
            throw new UdsException($"Request of {wire.Length} bytes needs ISO-TP segmentation, which is not available yet.");

        await _transport.SendAsync(new CanFrame(_requestCanId, wire), cancellationToken);
        var waited = timeout ?? DefaultTimeout;
        var deadline = DateTimeOffset.UtcNow + waited;

        // ISO-TP (ISO 15765-2) reassembly state for multi-frame responses.
        var reassembly = new List<byte>();
        int? expectedTotal = null;

        while (true)
        {
            var remaining = deadline - DateTimeOffset.UtcNow;
            if (remaining <= TimeSpan.Zero)
                throw new UdsTimeoutException(waited);

            cancellationToken.ThrowIfCancellationRequested();

            // ReadAsync returns null when its own deadline is reached (never throws
            // for an empty bus), so no linked CTS is needed here.
            var frame = await _transport.ReadAsync(remaining);
            if (frame is null)
                throw new UdsTimeoutException(waited);

            if (frame.Id != _responseCanId)
                continue; // background bus traffic; keep waiting

            var raw = frame.Data.ToArray();
            if (raw.Length < 1)
                throw new UdsException("Empty ECU response frame.");

            switch (raw[0] >> 4)
            {
                case 0x0: // single frame
                    var sfLength = raw[0] & 0x0F;
                    if (sfLength + 1 > raw.Length)
                        throw new UdsException("Malformed ISO-TP single frame: length exceeds DLC.");
                    return ParseResponse(raw[1..(1 + sfLength)], request.ServiceId);

                case 0x1: // first frame of a multi-frame response
                    if (raw.Length < 3)
                        throw new UdsException("Malformed ISO-TP first frame.");
                    expectedTotal = ((raw[0] & 0x0F) << 8) | raw[1];
                    reassembly.AddRange(raw[2..]);
                    continue;

                case 0x2: // consecutive frame
                    if (expectedTotal is null)
                        throw new UdsException("ISO-TP consecutive frame without a first frame.");
                    reassembly.AddRange(raw[1..]);
                    if (reassembly.Count >= expectedTotal.Value)
                        return ParseResponse(reassembly.ToArray()[..expectedTotal.Value], request.ServiceId);
                    continue;

                case 0x3: // flow control — ignore
                    continue;

                default: // not ISO-TP framed — treat the whole payload as a UDS response
                    return ParseResponse(raw, request.ServiceId);
            }
        }
    }

    private static UdsResponse ParseResponse(byte[] data, UdsServiceId requestedService)
    {
        if (data.Length < 1)
            throw new UdsException("Empty ECU response frame.");

        if (data[0] == 0x7F)
        {
            if (data.Length < 3)
                throw new UdsException("Malformed negative response: too short.");
            if ((UdsServiceId)data[1] != requestedService)
                throw new UdsException($"Negative response for a different service ({(UdsServiceId)data[1]}).");
            var code = (UdsNegativeResponseCode)data[2];
            return new UdsResponse(false, requestedService, Array.Empty<byte>(), code);
        }

        var positiveId = (byte)((byte)requestedService | 0x40);
        if (data[0] != positiveId)
            throw new UdsException($"Unexpected response id 0x{data[0]:X2}; expected 0x{positiveId:X2}.");

        var payload = data.Length > 1 ? data[1..].ToArray() : Array.Empty<byte>();
        return new UdsResponse(true, requestedService, payload, null);
    }

    public async Task<IReadOnlyList<DtcEntry>> ReadDtcsAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendRequestAsync(
            new UdsRequest(UdsServiceId.ReadDtcInformation, [0xFF], SubFunction: 0x02),
            cancellationToken: cancellationToken);
        if (!response.IsPositive)
            throw new UdsNegativeResponseException(response.NegativeCode!.Value, UdsServiceId.ReadDtcInformation);

        // Positive payload: [subFunction(02)][availabilityMask(FF)][count][dtc:3,status:1]...
        var p = response.Payload;
        if (p.Length < 3)
            throw new UdsException("Malformed ReadDTCInformation response.");
        var count = p[2];
        var entries = new List<DtcEntry>(count);
        var offset = 3;
        for (var i = 0; i < count; i++)
        {
            if (offset + 4 > p.Length)
                throw new UdsException("Malformed DTC list: truncated entry.");
            entries.Add(DtcEntry.Parse(p, offset));
            offset += 4;
        }
        return entries;
    }

    public async Task ClearDtcsAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendRequestAsync(
            new UdsRequest(UdsServiceId.ClearDiagnosticInformation, [0xFF, 0xFF, 0xFF]),
            cancellationToken: cancellationToken);
        if (!response.IsPositive)
            throw new UdsNegativeResponseException(response.NegativeCode!.Value, UdsServiceId.ClearDiagnosticInformation);
    }

    public async Task<byte[]> ReadDataByIdentifierAsync(ushort dataIdentifier, CancellationToken cancellationToken = default)
    {
        var didBytes = new byte[] { (byte)(dataIdentifier >> 8), (byte)(dataIdentifier & 0xFF) };
        var response = await SendRequestAsync(
            new UdsRequest(UdsServiceId.ReadDataByIdentifier, didBytes),
            cancellationToken: cancellationToken);
        if (!response.IsPositive)
            throw new UdsNegativeResponseException(response.NegativeCode!.Value, UdsServiceId.ReadDataByIdentifier);

        var p = response.Payload;
        if (p.Length < 2 || ((p[0] << 8) | p[1]) != dataIdentifier)
            throw new UdsException("ReadDataByIdentifier response did not echo the requested DID.");
        return p[2..];
    }

    public void Dispose()
    {
        if (_ownsTransport)
            _transport.Dispose();
    }
}
