namespace TufixCp.Domain.Diagnostics;

/// <summary>
/// Contract for the UDS (ISO 14229) diagnostic layer. One instance talks to one ECU.
/// Requests are single-frame at this layer; ISO-TP segmentation belongs to the
/// transport simulator (pending confirmation).
///
/// All operations enforce a frame timeout and surface failures as
/// <see cref="UdsTimeoutException"/> (no answer) or
/// <see cref="UdsNegativeResponseException"/> (ECU refusal with an NRC).
/// </summary>
public interface IUdsDiagnosticService : IDisposable
{
    Task<UdsResponse> SendRequestAsync(UdsRequest request, TimeSpan? timeout = null, CancellationToken cancellationToken = default);

    /// <summary>Reads all stored DTCs (service 0x19, sub 0x02).</summary>
    Task<IReadOnlyList<DtcEntry>> ReadDtcsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears all DTCs (service 0x14, group 0xFFFFFF). Never call on a component in
    /// CrashLatched state without a completed safety verification and authorization.
    /// </summary>
    Task ClearDtcsAsync(CancellationToken cancellationToken = default);

    Task<byte[]> ReadDataByIdentifierAsync(ushort dataIdentifier, CancellationToken cancellationToken = default);
}
