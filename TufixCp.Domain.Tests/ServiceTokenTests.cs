using TufixCp.Domain.Security;
using TufixCp.Domain.Tokens;
using Xunit;

namespace TufixCp.Domain.Tests;

/// <summary>
/// Offline service tokens: role/operation policy, expiry, tamper-proofing,
/// revocation, and technician handoff chains.
/// </summary>
public class ServiceTokenTests
{
    private const string Vin = "1HGCM82633A004352";

    private static (GatewayKeyRing Gateway, ServiceTokenIssuer Issuer, ServiceTokenValidator Validator) Create()
    {
        var gateway = GatewayKeyRing.CreateNew();
        return (gateway, new ServiceTokenIssuer(gateway), new ServiceTokenValidator(gateway));
    }

    /// <summary>Issues and decodes a token (the issuer returns a signed envelope).</summary>
    private static ServiceToken IssueValid(ServiceTokenIssuer issuer, ServiceTokenValidator validator,
        ServiceRole role, string vin, ServiceOperation operations, TimeSpan? lifetime = null)
    {
        var envelope = issuer.Issue(role, vin, operations, lifetime);
        var result = validator.Validate(envelope.Encode());
        Assert.True(result.IsValid, $"token should validate ({result.Reason})");
        return result.Token!;
    }

    // ── Role/operation policy ─────────────────────────────────────────────────────

    [Fact]
    public void TechnicianGetsDiagnosticsAndServiceModeOnly()
    {
        var permitted = ServiceTokenPolicy.PermittedOperations(ServiceRole.Technician);
        Assert.True(permitted.HasFlag(ServiceOperation.ReadDiagnostics));
        Assert.True(permitted.HasFlag(ServiceOperation.EnterServiceMode));
        Assert.True(permitted.HasFlag(ServiceOperation.ExitServiceMode));
        Assert.False(permitted.HasFlag(ServiceOperation.ClearCrashFlags));
        Assert.False(permitted.HasFlag(ServiceOperation.WriteConfiguration));
        Assert.False(permitted.HasFlag(ServiceOperation.UnlockTamper));
    }

    [Fact]
    public void MasterTechAddsCrashClearAndConfiguration()
    {
        var permitted = ServiceTokenPolicy.PermittedOperations(ServiceRole.MasterTech);
        Assert.True(permitted.HasFlag(ServiceOperation.ClearCrashFlags));
        Assert.True(permitted.HasFlag(ServiceOperation.WriteConfiguration));
        Assert.False(permitted.HasFlag(ServiceOperation.UnlockTamper));
    }

    [Fact]
    public void OnlyAdminCanUnlockTamper()
    {
        Assert.False(ServiceTokenPolicy.PermittedOperations(ServiceRole.Technician).HasFlag(ServiceOperation.UnlockTamper));
        Assert.False(ServiceTokenPolicy.PermittedOperations(ServiceRole.MasterTech).HasFlag(ServiceOperation.UnlockTamper));
        Assert.True(ServiceTokenPolicy.PermittedOperations(ServiceRole.Admin).HasFlag(ServiceOperation.UnlockTamper));
    }

    [Fact]
    public void AuthorizesChecksRoleOperationAndVinScope()
    {
        var (_, issuer, validator) = Create();
        var technician = IssueValid(issuer, validator, ServiceRole.Technician, Vin, ServiceOperation.ReadDiagnostics);

        Assert.True(ServiceTokenPolicy.Authorizes(technician, Vin, ServiceOperation.ReadDiagnostics));
        Assert.False(ServiceTokenPolicy.Authorizes(technician, Vin, ServiceOperation.ClearCrashFlags));
        Assert.False(ServiceTokenPolicy.Authorizes(technician, "OTHER-VIN-999999", ServiceOperation.ReadDiagnostics));
    }

    [Fact]
    public void MinimumRoleMappingIsMonotonic()
    {
        Assert.Equal(ServiceRole.Technician, ServiceTokenPolicy.MinimumRole(ServiceOperation.ReadDiagnostics));
        Assert.Equal(ServiceRole.Technician, ServiceTokenPolicy.MinimumRole(ServiceOperation.EnterServiceMode));
        Assert.Equal(ServiceRole.MasterTech, ServiceTokenPolicy.MinimumRole(ServiceOperation.ClearCrashFlags));
        Assert.Equal(ServiceRole.Admin, ServiceTokenPolicy.MinimumRole(ServiceOperation.UnlockTamper));
    }

    // ── Validation ────────────────────────────────────────────────────────────────

    [Fact]
    public void ValidTokenRoundTrips()
    {
        var (_, issuer, validator) = Create();
        var result = validator.Validate(
            issuer.Issue(ServiceRole.MasterTech, Vin, ServiceOperation.ClearCrashFlags).Encode());

        Assert.True(result.IsValid);
        Assert.Equal(ServiceRole.MasterTech, result.Token!.Role);
        Assert.Equal(Vin, result.Token!.VinScope);
        Assert.Null(result.Token!.ParentTokenId);
    }

    [Fact]
    public void ExpiredTokenIsRejected()
    {
        var (_, issuer, validator) = Create();
        var encoded = issuer.Issue(ServiceRole.Technician, Vin, ServiceOperation.ReadDiagnostics, TimeSpan.FromMilliseconds(1)).Encode();
        Thread.Sleep(30);

        var result = validator.Validate(encoded, DateTimeOffset.UtcNow);
        Assert.False(result.IsValid);
        Assert.Equal(ServiceTokenFailureReason.Expired, result.Reason);
    }

    [Fact]
    public void TamperedPayloadIsRejected()
    {
        var (_, issuer, validator) = Create();
        var encoded = issuer.Issue(ServiceRole.Technician, Vin, ServiceOperation.ReadDiagnostics).Encode();

        // Flip a character in the payload section (payload.signature).
        var parts = encoded.Split('.');
        var payload = parts[0].ToCharArray();
        payload[0] = payload[0] == 'A' ? 'B' : 'A';
        var tampered = $"{new string(payload)}.{parts[1]}";

        var result = validator.Validate(tampered);
        Assert.False(result.IsValid);
        Assert.True(result.Reason is ServiceTokenFailureReason.BadSignature or ServiceTokenFailureReason.Malformed);
    }

    [Fact]
    public void SignatureByAnotherGatewayIsRejected()
    {
        var (_, issuer, _) = Create();
        var encoded = issuer.Issue(ServiceRole.Technician, Vin, ServiceOperation.ReadDiagnostics).Encode();

        var (_, _, otherValidator) = Create(); // different gateway key pair
        var result = otherValidator.Validate(encoded);
        Assert.False(result.IsValid);
        Assert.Equal(ServiceTokenFailureReason.BadSignature, result.Reason);
    }

    [Fact]
    public void RevokedTokenIsRejected()
    {
        var (_, issuer, validator) = Create();
        var envelope = issuer.Issue(ServiceRole.Technician, Vin, ServiceOperation.ReadDiagnostics);
        var token = validator.Validate(envelope.Encode()).Token!;
        Assert.True(validator.Validate(envelope.Encode()).IsValid);

        validator.Revoke(token.TokenId);
        var result = validator.Validate(envelope.Encode());
        Assert.False(result.IsValid);
        Assert.Equal(ServiceTokenFailureReason.Revoked, result.Reason);
    }

    [Fact]
    public void MalformedStringIsRejected()
    {
        var (_, _, validator) = Create();
        Assert.False(validator.Validate("not-a-token").IsValid);
        Assert.Equal(ServiceTokenFailureReason.Malformed, validator.Validate("not-a-token").Reason);
    }

    // ── Handoff ───────────────────────────────────────────────────────────────────

    [Fact]
    public void HandoffNarrowsOperationsAndCapsExpiry()
    {
        var (_, issuer, validator) = Create();
        var parent = validator.Validate(
            issuer.Issue(ServiceRole.MasterTech, Vin,
                ServiceOperation.ReadDiagnostics | ServiceOperation.ClearCrashFlags,
                TimeSpan.FromHours(1)).Encode()).Token!;

        var handoffEnvelope = issuer.CreateHandoff(
            parent, ServiceOperation.ReadDiagnostics, TimeSpan.FromHours(10), "tech-bench");
        var handoff = validator.Validate(handoffEnvelope.Encode()).Token!;

        Assert.Equal(parent.TokenId, handoff.ParentTokenId);
        Assert.Equal(1, handoff.HandoffDepth);
        Assert.True(handoff.Operations.HasFlag(ServiceOperation.ReadDiagnostics));
        Assert.False(handoff.Operations.HasFlag(ServiceOperation.ClearCrashFlags));
        Assert.True(handoff.ExpiresAtUtc <= parent.ExpiresAtUtc, "Handoff expiry must be capped to the parent token.");
    }

    [Fact]
    public void HandoffCannotEscalateOperations()
    {
        var (_, issuer, validator) = Create();
        var technician = validator.Validate(
            issuer.Issue(ServiceRole.Technician, Vin, ServiceOperation.ReadDiagnostics).Encode()).Token!;

        Assert.Throws<ArgumentException>(() =>
            issuer.CreateHandoff(technician, ServiceOperation.UnlockTamper, null, "escalation-attempt"));
    }

    [Fact]
    public void HandoffChainStopsAtMaximumDepth()
    {
        var (_, issuer, validator) = Create();
        var current = validator.Validate(
            issuer.Issue(ServiceRole.Technician, Vin, ServiceOperation.ReadDiagnostics).Encode()).Token!;

        for (var depth = 1; depth <= ServiceTokenPolicy.MaxHandoffDepth; depth++)
        {
            current = validator.Validate(
                issuer.CreateHandoff(current, ServiceOperation.ReadDiagnostics, null, $"hop-{depth}").Encode()).Token!;
            Assert.Equal(depth, current.HandoffDepth);
        }

        Assert.Throws<InvalidOperationException>(() =>
            issuer.CreateHandoff(current, ServiceOperation.ReadDiagnostics, null, "one-hop-too-many"));
    }
}
