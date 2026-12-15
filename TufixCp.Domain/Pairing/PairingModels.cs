namespace TufixCp.Domain.Pairing;

/// <summary>
/// A single-use, time-boxed pairing challenge. The nonce is signed by the component's
/// provisioned private key; the gateway verifies it against the registered public key.
/// </summary>
public sealed record PairingChallenge(
    Guid Id,
    string Vin,
    string HardwareUid,
    byte[] Nonce,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc);

public enum PairingFailureReason
{
    None,
    MalformedInput,
    ExpiredChallenge,
    ReplayedChallenge,
    UnknownComponent,
    InvalidSignature,
    LockedOut
}

public sealed record PairingResult(
    bool Succeeded,
    PairingCertificate? Certificate,
    PairingFailureReason FailureReason,
    int RemainingAttempts);

/// <summary>
/// Gateway-signed binding of a component's Hardware UID to a vehicle VIN.
/// Verifiable offline with the gateway public key only.
/// </summary>
public sealed record PairingCertificate(
    string Serial,
    string Vin,
    string HardwareUid,
    string ComponentPublicKeyFingerprint,
    DateTimeOffset IssuedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    byte[] GatewaySignature)
{
    public bool IsActiveAt(DateTimeOffset nowUtc) => nowUtc >= IssuedAtUtc && nowUtc <= ExpiresAtUtc;
}
