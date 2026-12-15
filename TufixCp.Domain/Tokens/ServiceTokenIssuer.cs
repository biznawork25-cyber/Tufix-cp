using System.Text.Json;
using System.Text.Json.Serialization;
using TufixCp.Domain.Security;

namespace TufixCp.Domain.Tokens;

/// <summary>
/// Issues and countersigns offline service tokens with the gateway key. Handoff:
/// an interrupted session can be continued by deriving a child token whose
/// operations are a subset of the parent's, referencing the parent's id, with an
/// expiry never beyond the parent's.
/// </summary>
public sealed class ServiceTokenIssuer(GatewayKeyRing keyRing)
{
    internal static readonly JsonSerializerOptions SerializerOptions = new()
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly GatewayKeyRing _keyRing = keyRing ?? throw new ArgumentNullException(nameof(keyRing));

    public ServiceTokenEnvelope Issue(
        ServiceRole role,
        string vin,
        ServiceOperation operations,
        TimeSpan? lifetime = null,
        string issuedBy = "gateway")
    {
        var requested = lifetime ?? ServiceTokenPolicy.DefaultTokenLifetime;
        if (requested <= TimeSpan.Zero)
            throw new ArgumentException("Token lifetime must be positive.", nameof(lifetime));
        if (requested > ServiceTokenPolicy.MaxTokenLifetime)
            throw new ArgumentException($"Token lifetime cannot exceed {ServiceTokenPolicy.MaxTokenLifetime.TotalDays} days.", nameof(lifetime));
        if (string.IsNullOrWhiteSpace(vin))
            throw new ArgumentException("VIN scope is required.", nameof(vin));

        var permitted = ServiceTokenPolicy.PermittedOperations(role);
        if ((operations & ~permitted) != 0)
            throw new ArgumentException($"Role {role} may not be granted operations: {operations & ~permitted}.", nameof(operations));

        var now = DateTimeOffset.UtcNow;
        var token = new ServiceToken(
            Guid.NewGuid(), role, vin.Trim().ToUpperInvariant(), operations,
            now, now + requested, issuedBy, ParentTokenId: null, HandoffDepth: 0);
        return Sign(token);
    }

    /// <summary>Derives a continuation token for an interrupted session.</summary>
    public ServiceTokenEnvelope CreateHandoff(
        ServiceToken parent,
        ServiceOperation operations,
        TimeSpan? lifetime = null,
        string issuedBy = "gateway")
    {
        ArgumentNullException.ThrowIfNull(parent);
        if (parent.HandoffDepth >= ServiceTokenPolicy.MaxHandoffDepth)
            throw new InvalidOperationException($"Handoff chain limit reached ({ServiceTokenPolicy.MaxHandoffDepth}).");
        if ((operations & ~parent.Operations) != 0)
            throw new ArgumentException("A handoff token cannot grant operations the parent token did not carry.", nameof(operations));

        var now = DateTimeOffset.UtcNow;
        var expires = now + (lifetime ?? ServiceTokenPolicy.DefaultTokenLifetime);
        if (expires > parent.ExpiresAtUtc)
            expires = parent.ExpiresAtUtc;

        var token = new ServiceToken(
            Guid.NewGuid(), parent.Role, parent.VinScope, operations,
            now, expires, issuedBy, parent.TokenId, parent.HandoffDepth + 1);
        return Sign(token);
    }

    private ServiceTokenEnvelope Sign(ServiceToken token)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(token, SerializerOptions);
        var signature = _keyRing.SignData(payload);
        return new ServiceTokenEnvelope(Base64UrlCodec.EncodeToString(payload), Base64UrlCodec.EncodeToString(signature));
    }
}
