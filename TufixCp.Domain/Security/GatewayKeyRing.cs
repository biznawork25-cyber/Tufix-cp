using System.Security.Cryptography;

namespace TufixCp.Domain.Security;

/// <summary>
/// Holds the master gateway ECDSA P-256 signing key. Pairing certificates and offline
/// service tokens are signed with this key; workshops only ever need the public half
/// for offline verification.
/// </summary>
public sealed class GatewayKeyRing : IDisposable
{
    private readonly ECDsa _signingKey;

    public GatewayKeyRing(ECDsa signingKey)
    {
        ArgumentNullException.ThrowIfNull(signingKey);
        if (signingKey.KeySize != 256)
            throw new ArgumentException("Gateway signing key must be P-256 (256-bit).", nameof(signingKey));
        _signingKey = signingKey;
    }

    /// <summary>Creates a fresh random gateway key (development / simulator use).</summary>
    public static GatewayKeyRing CreateNew() => new(ECDsa.Create(ECCurve.NamedCurves.nistP256));

    /// <summary>Loads a password-encrypted PKCS#8 private key (production use).</summary>
    public static GatewayKeyRing Open(byte[] encryptedPkcs8, ReadOnlySpan<char> password)
    {
        var key = ECDsa.Create();
        try
        {
            key.ImportEncryptedPkcs8PrivateKey(password, encryptedPkcs8, out _);
            return new GatewayKeyRing(key);
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    /// <summary>Exports the private key encrypted with AES-256-CBC / PBKDF2-SHA256 (210k iterations).</summary>
    public byte[] ExportEncryptedPkcs8PrivateKey(ReadOnlySpan<char> password) =>
        _signingKey.ExportEncryptedPkcs8PrivateKey(
            password,
            new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 210_000));

    /// <summary>Public half to distribute to workshops and diagnostic tools for offline verification.</summary>
    public string ExportPublicKeyBase64() => Convert.ToBase64String(_signingKey.ExportSubjectPublicKeyInfo());

    public byte[] SignData(ReadOnlySpan<byte> data) =>
        _signingKey.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    public bool VerifyData(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature) =>
        _signingKey.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    public void Dispose() => _signingKey.Dispose();
}
