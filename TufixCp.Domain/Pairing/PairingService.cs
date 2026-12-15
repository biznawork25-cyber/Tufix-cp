using System.IO;
using System.Security.Cryptography;
using System.Text;
using TufixCp.Domain.Security;

namespace TufixCp.Domain.Pairing;

/// <summary>
/// Cryptographic component pairing: ECDSA P-256 challenge/response handshake binding
/// a component's Hardware UID to a vehicle VIN, then issues a gateway-signed
/// <see cref="PairingCertificate"/>.
///
/// Hardening built in:
/// <list type="bullet">
/// <item>Challenges are single-use and expire (default 2 minutes) — no replay.</item>
/// <item>Failed attempts are counted per Hardware UID; exhausting the limit locks out
/// pairing (the caller transitions the component to TamperLocked).</item>
/// <item>Only components whose public key was provisioned/registered can ever pair.</item>
/// </list>
/// </summary>
public sealed class PairingService
{
    public const int ChallengeNonceSize = 32;
    public const int MaxPairingAttempts = 5;
    public static readonly TimeSpan DefaultChallengeTtl = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan DefaultCertificateLifetime = TimeSpan.FromDays(365);

    private readonly GatewayKeyRing _gatewayKeyRing;
    private readonly IReadOnlyDictionary<string, string> _registeredComponentKeys; // Hardware UID -> SPKI (base64)
    private readonly TimeSpan _challengeTtl;
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _failedAttempts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Guid> _consumedChallenges = new();

    public PairingService(GatewayKeyRing gatewayKeyRing, IReadOnlyDictionary<string, string> registeredComponentKeys, TimeSpan? challengeTtl = null)
    {
        _gatewayKeyRing = gatewayKeyRing ?? throw new ArgumentNullException(nameof(gatewayKeyRing));
        _registeredComponentKeys = registeredComponentKeys ?? throw new ArgumentNullException(nameof(registeredComponentKeys));
        _challengeTtl = challengeTtl ?? DefaultChallengeTtl;
    }

    public PairingChallenge BeginPairing(string vin, string hardwareUid)
    {
        ValidateVin(vin);
        ValidateHardwareUid(hardwareUid);
        var now = DateTimeOffset.UtcNow;
        return new PairingChallenge(
            Guid.NewGuid(),
            vin.Trim().ToUpperInvariant(),
            hardwareUid.Trim().ToUpperInvariant(),
            RandomNumberGenerator.GetBytes(ChallengeNonceSize),
            now,
            now + _challengeTtl);
    }

    public PairingResult CompletePairing(PairingChallenge challenge, byte[] signature)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        ArgumentNullException.ThrowIfNull(signature);

        lock (_gate)
        {
            if (_consumedChallenges.Contains(challenge.Id))
                return Fail(challenge, PairingFailureReason.ReplayedChallenge);

            if (DateTimeOffset.UtcNow > challenge.ExpiresAtUtc)
                return Fail(challenge, PairingFailureReason.ExpiredChallenge);

            if (!_registeredComponentKeys.TryGetValue(challenge.HardwareUid, out var publicKeyBase64))
                return Fail(challenge, PairingFailureReason.UnknownComponent);

            var failedSoFar = _failedAttempts.TryGetValue(challenge.HardwareUid, out var n) ? n : 0;
            if (failedSoFar >= MaxPairingAttempts)
                return Fail(challenge, PairingFailureReason.LockedOut);

            if (signature.Length == 0)
                return Fail(challenge, PairingFailureReason.MalformedInput);

            byte[] message = BuildChallengeMessage(challenge.Vin, challenge.HardwareUid, challenge.Nonce);
            using var componentKey = ECDsa.Create();
            try
            {
                componentKey.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKeyBase64), out _);
            }
            catch (CryptographicException)
            {
                return Fail(challenge, PairingFailureReason.UnknownComponent);
            }

            var valid = componentKey.VerifyData(message, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            if (!valid)
            {
                _failedAttempts[challenge.HardwareUid] = failedSoFar + 1;
                var remaining = Math.Max(0, MaxPairingAttempts - (failedSoFar + 1));
                var reason = remaining == 0 ? PairingFailureReason.LockedOut : PairingFailureReason.InvalidSignature;
                return new PairingResult(false, null, reason, remaining);
            }

            _consumedChallenges.Add(challenge.Id);
            _failedAttempts.Remove(challenge.HardwareUid);
            var certificate = IssueCertificate(challenge.Vin, challenge.HardwareUid);
            return new PairingResult(true, certificate, PairingFailureReason.None, MaxPairingAttempts);
        }
    }

    /// <summary>Issues a gateway-signed certificate binding Hardware UID to VIN.</summary>
    public PairingCertificate IssueCertificate(string vin, string hardwareUid, TimeSpan? validity = null)
    {
        ValidateVin(vin);
        ValidateHardwareUid(hardwareUid);

        var serial = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var issued = DateTimeOffset.UtcNow;
        var expires = issued + (validity ?? DefaultCertificateLifetime);
        var fingerprint = ComputeKeyFingerprint(hardwareUid);
        var signature = _gatewayKeyRing.SignData(
            BuildCertificateMessage(serial, vin, hardwareUid, fingerprint, issued, expires));

        return new PairingCertificate(
            serial,
            vin.Trim().ToUpperInvariant(),
            hardwareUid.Trim().ToUpperInvariant(),
            fingerprint,
            issued,
            expires,
            signature);
    }

    /// <summary>Offline verification of a certificate against the gateway key.</summary>
    public bool VerifyCertificate(PairingCertificate certificate, DateTimeOffset? nowUtc = null)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        if (!certificate.IsActiveAt(now))
            return false;

        var message = BuildCertificateMessage(
            certificate.Serial, certificate.Vin, certificate.HardwareUid,
            certificate.ComponentPublicKeyFingerprint, certificate.IssuedAtUtc, certificate.ExpiresAtUtc);
        return _gatewayKeyRing.VerifyData(message, certificate.GatewaySignature);
    }

    /// <summary>Public so a component-side simulator can sign the same canonical message.</summary>
    public static byte[] BuildChallengeMessage(string vin, string hardwareUid, byte[] nonce)
    {
        var vinBytes = Encoding.UTF8.GetBytes(vin.ToUpperInvariant());
        var uidBytes = Encoding.UTF8.GetBytes(hardwareUid.ToUpperInvariant());
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write7BitEncodedInt(vinBytes.Length);
        writer.Write(vinBytes);
        writer.Write7BitEncodedInt(uidBytes.Length);
        writer.Write(uidBytes);
        writer.Write(nonce);
        writer.Flush();
        return stream.ToArray();
    }

    internal static byte[] BuildCertificateMessage(
        string serial, string vin, string hardwareUid, string fingerprint,
        DateTimeOffset issuedAtUtc, DateTimeOffset expiresAtUtc)
    {
        var serialBytes = Encoding.UTF8.GetBytes(serial);
        var vinBytes = Encoding.UTF8.GetBytes(vin.ToUpperInvariant());
        var uidBytes = Encoding.UTF8.GetBytes(hardwareUid.ToUpperInvariant());
        var fpBytes = Encoding.UTF8.GetBytes(fingerprint);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write7BitEncodedInt(serialBytes.Length);
        writer.Write(serialBytes);
        writer.Write7BitEncodedInt(vinBytes.Length);
        writer.Write(vinBytes);
        writer.Write7BitEncodedInt(uidBytes.Length);
        writer.Write(uidBytes);
        writer.Write7BitEncodedInt(fpBytes.Length);
        writer.Write(fpBytes);
        writer.Write(issuedAtUtc.ToUnixTimeMilliseconds());
        writer.Write(expiresAtUtc.ToUnixTimeMilliseconds());
        writer.Flush();
        return stream.ToArray();
    }

    private PairingResult Fail(PairingChallenge challenge, PairingFailureReason reason)
    {
        var remaining = MaxPairingAttempts - (_failedAttempts.TryGetValue(challenge.HardwareUid, out var n) ? n : 0);
        return new PairingResult(false, null, reason, Math.Max(0, remaining));
    }

    private string ComputeKeyFingerprint(string hardwareUid)
    {
        var spki = Convert.FromBase64String(_registeredComponentKeys[hardwareUid.Trim().ToUpperInvariant()]);
        var digest = SHA256.HashData(spki);
        return Convert.ToHexString(digest)[..16]; // short 8-byte fingerprint
    }

    private static void ValidateVin(string vin)
    {
        if (string.IsNullOrWhiteSpace(vin) || vin.Trim().Length != 17)
            throw new ArgumentException("VIN must be exactly 17 characters.", nameof(vin));
    }

    private static void ValidateHardwareUid(string hardwareUid)
    {
        if (string.IsNullOrWhiteSpace(hardwareUid) || hardwareUid.Trim().Length is < 4 or > 64)
            throw new ArgumentException("Hardware UID must be 4-64 characters.", nameof(hardwareUid));
    }
}
