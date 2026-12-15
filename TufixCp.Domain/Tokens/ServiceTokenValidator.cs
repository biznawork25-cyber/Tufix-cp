using System.Text.Json;
using TufixCp.Domain.Security;

namespace TufixCp.Domain.Tokens;

/// <summary>
/// Fully offline token validation: ECDSA signature, expiry, and an optional local
/// revocation set. No OEM cloud connection is required at any point.
/// </summary>
public sealed class ServiceTokenValidator
{
    private readonly GatewayKeyRing _keyRing;
    private readonly object _gate = new();
    private readonly HashSet<Guid> _revokedTokenIds = new();

    public ServiceTokenValidator(GatewayKeyRing keyRing)
    {
        _keyRing = keyRing ?? throw new ArgumentNullException(nameof(keyRing));
    }

    public void Revoke(Guid tokenId)
    {
        lock (_gate) _revokedTokenIds.Add(tokenId);
    }

    public bool IsRevoked(Guid tokenId)
    {
        lock (_gate) return _revokedTokenIds.Contains(tokenId);
    }

    public ServiceTokenValidationResult Validate(string encodedToken, DateTimeOffset? nowUtc = null)
    {
        if (!ServiceTokenEnvelope.TryDecode(encodedToken, out var envelope) || envelope is null)
            return ServiceTokenValidationResult.Fail(ServiceTokenFailureReason.Malformed);

        byte[] payload;
        byte[] signature;
        try
        {
            payload = Base64UrlCodec.DecodeFromString(envelope.Payload);
            signature = Base64UrlCodec.DecodeFromString(envelope.Signature);
        }
        catch (FormatException)
        {
            return ServiceTokenValidationResult.Fail(ServiceTokenFailureReason.Malformed);
        }

        if (!_keyRing.VerifyData(payload, signature))
            return ServiceTokenValidationResult.Fail(ServiceTokenFailureReason.BadSignature);

        ServiceToken? token;
        try
        {
            token = JsonSerializer.Deserialize<ServiceToken>(payload, ServiceTokenIssuer.SerializerOptions);
        }
        catch (JsonException)
        {
            return ServiceTokenValidationResult.Fail(ServiceTokenFailureReason.Malformed);
        }

        if (token is null)
            return ServiceTokenValidationResult.Fail(ServiceTokenFailureReason.Malformed);

        var now = nowUtc ?? DateTimeOffset.UtcNow;
        if (now > token.ExpiresAtUtc)
            return ServiceTokenValidationResult.Fail(ServiceTokenFailureReason.Expired);

        if (IsRevoked(token.TokenId))
            return ServiceTokenValidationResult.Fail(ServiceTokenFailureReason.Revoked);

        return ServiceTokenValidationResult.Ok(token);
    }
}
