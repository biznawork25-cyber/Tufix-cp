using System.Text.Json.Serialization;

namespace TufixCp.Domain.Tokens;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ServiceRole
{
    Technician,
    MasterTech,
    Admin
}

[Flags]
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ServiceOperation
{
    None = 0,
    ReadDiagnostics = 1 << 0,
    EnterServiceMode = 1 << 1,
    ExitServiceMode = 1 << 2,
    ClearCrashFlags = 1 << 3,
    WriteConfiguration = 1 << 4,
    UnlockTamper = 1 << 5
}

/// <summary>
/// A signed, time-limited, offline-verifiable service token scoped to one VIN.
/// Signed with the gateway ECDSA key, so a workshop needs only the gateway public
/// key — no OEM cloud connection — to validate a repair session.
/// </summary>
public sealed record ServiceToken(
    Guid TokenId,
    ServiceRole Role,
    string VinScope,
    ServiceOperation Operations,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    string IssuedBy,
    Guid? ParentTokenId,
    int HandoffDepth);

/// <summary>Wire format: Base64Url(payload) + "." + Base64Url(signature).</summary>
public sealed record ServiceTokenEnvelope(string Payload, string Signature)
{
    public string Encode() => $"{Payload}.{Signature}";

    public static bool TryDecode(string encoded, out ServiceTokenEnvelope? envelope)
    {
        envelope = null;
        if (string.IsNullOrWhiteSpace(encoded))
            return false;
        var parts = encoded.Split('.');
        if (parts.Length != 2 || parts[0].Length == 0 || parts[1].Length == 0)
            return false;
        envelope = new ServiceTokenEnvelope(parts[0], parts[1]);
        return true;
    }
}

public enum ServiceTokenFailureReason
{
    None,
    Malformed,
    BadSignature,
    Expired,
    Revoked
}

public sealed record ServiceTokenValidationResult(bool IsValid, ServiceToken? Token, ServiceTokenFailureReason Reason)
{
    public static ServiceTokenValidationResult Fail(ServiceTokenFailureReason reason) => new(false, null, reason);
    public static ServiceTokenValidationResult Ok(ServiceToken token) => new(true, token, ServiceTokenFailureReason.None);
}

/// <summary>Role/operation policy shared by the issuer, validators, and latch management.</summary>
public static class ServiceTokenPolicy
{
    public const int MaxHandoffDepth = 3;
    public static readonly TimeSpan DefaultTokenLifetime = TimeSpan.FromHours(72);
    public static readonly TimeSpan MaxTokenLifetime = TimeSpan.FromDays(30);

    /// <summary>Operations each role may ever be granted; the issuer enforces this ceiling.</summary>
    public static ServiceOperation PermittedOperations(ServiceRole role) => role switch
    {
        ServiceRole.Technician => ServiceOperation.ReadDiagnostics
                                | ServiceOperation.EnterServiceMode
                                | ServiceOperation.ExitServiceMode,
        ServiceRole.MasterTech => PermittedOperations(ServiceRole.Technician)
                                | ServiceOperation.ClearCrashFlags
                                | ServiceOperation.WriteConfiguration,
        ServiceRole.Admin => PermittedOperations(ServiceRole.MasterTech)
                           | ServiceOperation.UnlockTamper,
        _ => ServiceOperation.None
    };

    public static ServiceRole MinimumRole(ServiceOperation operation) => operation switch
    {
        ServiceOperation.None => ServiceRole.Technician,
        ServiceOperation.UnlockTamper => ServiceRole.Admin,
        ServiceOperation.ClearCrashFlags or ServiceOperation.WriteConfiguration => ServiceRole.MasterTech,
        _ => ServiceRole.Technician
    };

    /// <summary>Full authorization check: VIN scope, operation grant, and minimum role.</summary>
    public static bool Authorizes(ServiceToken token, string vin, ServiceOperation operation) =>
        token.VinScope == vin &&
        token.Operations.HasFlag(operation) &&
        token.Role >= MinimumRole(operation);
}
