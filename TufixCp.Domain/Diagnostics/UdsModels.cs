using System.Text.Json.Serialization;

namespace TufixCp.Domain.Diagnostics;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UdsServiceId : byte
{
    DiagnosticSessionControl = 0x10,
    EcuReset = 0x11,
    ClearDiagnosticInformation = 0x14,
    ReadDtcInformation = 0x19,
    ReadDataByIdentifier = 0x22,
    WriteDataByIdentifier = 0x2E,
    SecurityAccess = 0x27,
    RoutineControl = 0x31,
    TesterPresent = 0x3E
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UdsNegativeResponseCode : byte
{
    GeneralReject = 0x10,
    ServiceNotSupported = 0x11,
    SubFunctionNotSupported = 0x12,
    IncorrectMessageLengthOrInvalidFormat = 0x13,
    ResponseTooLong = 0x14,
    ConditionsNotCorrect = 0x22,
    RequestOutOfRange = 0x31,
    SecurityAccessDenied = 0x33,
    RequestSequenceError = 0x24,
    InvalidKey = 0x35,
    ExceededNumberOfAttempts = 0x36,
    RequiredTimeDelayNotExpired = 0x37,
    GeneralProgrammingFailure = 0x72,
    RequestCorrectlyReceivedResponsePending = 0x78,
    SubFunctionNotSupportedInActiveSession = 0x7E,
    ServiceNotSupportedInActiveSession = 0x7F
}

[Flags]
public enum DtcStatus : byte
{
    None = 0,
    TestFailed = 0x01,
    TestFailedThisOperationCycle = 0x02,
    Pending = 0x04,
    Confirmed = 0x08,
    TestNotCompletedSinceLastClear = 0x10,
    TestFailedSinceLastClear = 0x20,
    TestNotCompletedThisOperationCycle = 0x40,
    WarningIndicatorRequested = 0x80
}

public sealed record UdsRequest(UdsServiceId ServiceId, byte[] Payload, byte? SubFunction = null)
{
    public byte[] ToWireBytes()
    {
        var wire = new byte[1 + (SubFunction is null ? 0 : 1) + Payload.Length];
        wire[0] = (byte)ServiceId;
        var offset = 1;
        if (SubFunction is { } sub)
            wire[offset++] = sub;
        Payload.CopyTo(wire, offset);
        return wire;
    }
}

/// <summary>
/// For positive responses, <see cref="UdsResponse.Payload"/> is everything after the
/// response service id (so it includes the sub-function). For negative responses the
/// payload is empty and <see cref="UdsResponse.NegativeCode"/> carries the NRC.
/// </summary>
public sealed record UdsResponse(
    bool IsPositive,
    UdsServiceId ServiceId,
    byte[] Payload,
    UdsNegativeResponseCode? NegativeCode);

public sealed record DtcEntry(uint Code, DtcStatus Status)
{
    public static DtcEntry Parse(byte[] bytes, int offset) =>
        new(((uint)bytes[offset] << 16) | ((uint)bytes[offset + 1] << 8) | bytes[offset + 2], (DtcStatus)bytes[offset + 3]);
}

public class UdsException(string message) : Exception(message);

public sealed class UdsTimeoutException(TimeSpan waited)
    : UdsException($"No ECU response within {waited.TotalMilliseconds:F0} ms (frame timeout).")
{
    public TimeSpan Waited { get; } = waited;
}

public sealed class UdsNegativeResponseException(UdsNegativeResponseCode code, UdsServiceId service)
    : UdsException($"ECU rejected {service} with negative response code {code} (0x{(byte)code:X2}).")
{
    public UdsNegativeResponseCode NegativeCode { get; } = code;
}
