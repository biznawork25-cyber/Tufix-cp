using System.Security.Cryptography;
using TufixCp.Domain.Pairing;
using TufixCp.Domain.Security;
using Xunit;

namespace TufixCp.Domain.Tests;

/// <summary>
/// Cryptographic pairing handshake: success, spoofed identities, mismatched VINs,
/// invalid signatures, replays, and lockout after repeated failures.
/// </summary>
public class PairingServiceTests
{
    private const string ValidVin = "1HGCM82633A004352";

    private static (GatewayKeyRing Gateway, ECDsa ComponentKey, PairingService Service) CreateService(
        string hardwareUid = "HW-UID-0001", TimeSpan? ttl = null)
    {
        var gateway = GatewayKeyRing.CreateNew();
        var componentKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var registered = new Dictionary<string, string>
        {
            [hardwareUid] = Convert.ToBase64String(componentKey.ExportSubjectPublicKeyInfo())
        };
        var service = new PairingService(gateway, registered, ttl);
        return (gateway, componentKey, service);
    }

    private static byte[] Sign(ECDsa key, PairingChallenge challenge) =>
        key.SignData(
            PairingService.BuildChallengeMessage(challenge.Vin, challenge.HardwareUid, challenge.Nonce),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);

    [Fact]
    public void SuccessfulHandshake_ProducesVerifiableCertificateBindingVinAndUid()
    {
        var (gateway, key, service) = CreateService();

        var challenge = service.BeginPairing(ValidVin, "HW-UID-0001");
        var result = service.CompletePairing(challenge, Sign(key, challenge));

        Assert.True(result.Succeeded);
        Assert.NotNull(result.Certificate);
        Assert.True(service.VerifyCertificate(result.Certificate!));
        Assert.Equal(ValidVin, result.Certificate!.Vin);
        Assert.Equal("HW-UID-0001", result.Certificate!.HardwareUid);
        GC.KeepAlive(gateway);
    }

    [Fact]
    public void SpoofedComponentKey_IsRejected()
    {
        var (_, realKey, service) = CreateService();
        var impostor = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var challenge = service.BeginPairing(ValidVin, "HW-UID-0001");
        var result = service.CompletePairing(challenge, Sign(impostor, challenge));

        Assert.False(result.Succeeded);
        Assert.Equal(PairingFailureReason.InvalidSignature, result.FailureReason);
        Assert.Null(result.Certificate);
        GC.KeepAlive(realKey);
    }

    [Fact]
    public void MismatchedVinInSignature_IsRejected()
    {
        var (_, key, service) = CreateService();

        var challenge = service.BeginPairing(ValidVin, "HW-UID-0001");
        // Sign a message for a DIFFERENT VIN — proves the VIN is cryptographically bound.
        var wrongVinMessage = PairingService.BuildChallengeMessage(
            "2FTDF0834ABA12345", challenge.HardwareUid, challenge.Nonce);
        var signature = key.SignData(wrongVinMessage, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        var result = service.CompletePairing(challenge, signature);
        Assert.False(result.Succeeded);
        Assert.Equal(PairingFailureReason.InvalidSignature, result.FailureReason);
    }

    [Fact]
    public void GarbageSignature_IsRejected()
    {
        var (_, key, service) = CreateService();

        var challenge = service.BeginPairing(ValidVin, "HW-UID-0001");
        var result = service.CompletePairing(challenge, new byte[] { 1, 2, 3, 4, 5 });

        Assert.False(result.Succeeded);
        Assert.Equal(PairingFailureReason.InvalidSignature, result.FailureReason);
        GC.KeepAlive(key);
    }

    [Fact]
    public void UnregisteredHardwareUid_CannotPair()
    {
        var (_, _, service) = CreateService();

        var challenge = service.BeginPairing(ValidVin, "UNKNOWN-UID");
        var result = service.CompletePairing(challenge, new byte[] { 9, 9, 9 });

        Assert.False(result.Succeeded);
        Assert.Equal(PairingFailureReason.UnknownComponent, result.FailureReason);
    }

    [Fact]
    public void ChallengeIsSingleUse_ReplayIsRejected()
    {
        var (_, key, service) = CreateService();

        var challenge = service.BeginPairing(ValidVin, "HW-UID-0001");
        var signature = Sign(key, challenge);

        Assert.True(service.CompletePairing(challenge, signature).Succeeded);
        var replay = service.CompletePairing(challenge, signature);
        Assert.False(replay.Succeeded);
        Assert.Equal(PairingFailureReason.ReplayedChallenge, replay.FailureReason);
    }

    [Fact]
    public void ExpiredChallenge_IsRejected()
    {
        var (_, key, service) = CreateService(ttl: TimeSpan.FromMilliseconds(10));

        var challenge = service.BeginPairing(ValidVin, "HW-UID-0001");
        Thread.Sleep(60);
        var result = service.CompletePairing(challenge, Sign(key, challenge));

        Assert.False(result.Succeeded);
        Assert.Equal(PairingFailureReason.ExpiredChallenge, result.FailureReason);
    }

    [Fact]
    public void RepeatedFailures_LockOutTheComponent()
    {
        var (_, key, service) = CreateService();

        PairingResult last = null!;
        for (var attempt = 0; attempt < PairingService.MaxPairingAttempts; attempt++)
        {
            var challenge = service.BeginPairing(ValidVin, "HW-UID-0001");
            last = service.CompletePairing(challenge, new byte[] { 0xDE, 0xAD });
            Assert.False(last.Succeeded);
            if (attempt < PairingService.MaxPairingAttempts - 1)
                Assert.Equal(PairingService.MaxPairingAttempts - attempt - 1, last.RemainingAttempts);
        }

        Assert.Equal(PairingFailureReason.LockedOut, last.FailureReason);
        Assert.Equal(0, last.RemainingAttempts);

        // A valid signature no longer helps after lockout.
        var finalChallenge = service.BeginPairing(ValidVin, "HW-UID-0001");
        var final = service.CompletePairing(finalChallenge, Sign(key, finalChallenge));
        Assert.False(final.Succeeded);
        Assert.Equal(PairingFailureReason.LockedOut, final.FailureReason);
    }

    [Fact]
    public void NonceIsFreshPerChallenge()
    {
        var (_, _, service) = CreateService();
        var a = service.BeginPairing(ValidVin, "HW-UID-0001");
        var b = service.BeginPairing(ValidVin, "HW-UID-0001");
        Assert.NotEqual(a.Nonce, b.Nonce);
        Assert.Equal(PairingService.ChallengeNonceSize, a.Nonce.Length);
    }
}
