using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace TufixCp.Models;

/// <summary>
/// User roles in the system with strict separation of duties.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum UserRole
{
    Administrator,
    Technician,
    Reviewer
}

/// <summary>
/// Work order status following the 7-stage state machine with separation of duties enforcement.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WorkOrderStatus
{
    /// <summary>Initial draft state after creation by Technician or Administrator</summary>
    Draft,

    /// <summary>Compatibility assessment in progress</summary>
    PendingCompatibility,

    /// <summary>Compatibility confirmed; ownership evidence required</summary>
    PendingOwnership,

    /// <summary>Ownership evidence submitted; awaiting independent review</summary>
    PendingOwnershipReview,

    /// <summary>Ownership approved; awaiting independent referral approval (distinct third party)</summary>
    PendingReferralApproval,

    /// <summary>Referral approved by independent reviewer; ready for provider referral recording</summary>
    ApprovedForReferral,

    /// <summary>Authorized provider referral recorded</summary>
    Referred,

    /// <summary>Work order completed and closed</summary>
    Closed,

    /// <summary>Terminal state: compatibility check failed - component incompatible</summary>
    BlockedIncompatible,

    /// <summary>Terminal state: ownership evidence rejected by reviewer</summary>
    OwnershipRejected
}

/// <summary>
/// Audit event categories for filtering and compliance.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AuditCategory
{
    Account,
    Vehicle,
    Module,
    Workflow,
    Evidence,
    Referral,
    Simulator
}

/// <summary>
/// User account with PBKDF2 password hashing, lockout tracking, and role-based access.
/// </summary>
public sealed record User(
    string Id,
    string Username,
    UserRole Role,
    string PasswordHash,
    string PasswordSalt,
    bool IsDisabled,
    bool MustChangePassword,
    int FailedLoginAttempts,
    DateTimeOffset? LockoutEndUtc,
    DateTimeOffset CreatedAt
)
{
    public static User Create(string username, string password, UserRole role)
    {
        var id = Guid.NewGuid().ToString("N");
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = HashPassword(password, salt);
        return new User(
            id,
            username.Trim(),
            role,
            Convert.ToBase64String(hash),
            Convert.ToBase64String(salt),
            false,
            role != UserRole.Administrator, // Admin-created users must change password
            0,
            null,
            DateTimeOffset.UtcNow
        );
    }

    public static byte[] HashPassword(string password, byte[] salt, int iterations = 100_000)
    {
        using var pbkdf2 = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA256);
        return pbkdf2.GetBytes(32);
    }

    public bool VerifyPassword(string password)
    {
        if (string.IsNullOrEmpty(password) || password.Length > 128)
            return false;

        try
        {
            var salt = Convert.FromBase64String(PasswordSalt);
            var expectedHash = Convert.FromBase64String(PasswordHash);
            var actualHash = HashPassword(password, salt);
            return CryptographicOperations.FixedTimeEquals(actualHash, expectedHash);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public User WithPassword(string newPassword)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = HashPassword(newPassword, salt);
        return this with
        {
            PasswordHash = Convert.ToBase64String(hash),
            PasswordSalt = Convert.ToBase64String(salt),
            MustChangePassword = false
        };
    }

    public User WithRole(UserRole newRole) => this with { Role = newRole };
    public User WithDisabled(bool disabled) => this with { IsDisabled = disabled };
    public User WithFailedLogin(int attempts, DateTimeOffset? lockoutEnd) => this with { FailedLoginAttempts = attempts, LockoutEndUtc = lockoutEnd };
    public User ResetFailedLogins() => this with { FailedLoginAttempts = 0, LockoutEndUtc = null };
}

/// <summary>
/// Public user representation (no sensitive data) for API responses.
/// </summary>
public sealed record PublicUser(
    string Id,
    string Username,
    UserRole Role,
    bool IsDisabled,
    bool MustChangePassword,
    DateTimeOffset CreatedAt
)
{
    public static PublicUser From(User user) => new(
        user.Id,
        user.Username,
        user.Role,
        user.IsDisabled,
        user.MustChangePassword,
        user.CreatedAt
    );
}

/// <summary>
/// Vehicle record with shop label and VIN suffix only (no full VIN or PII).
/// </summary>
public sealed record Vehicle(
    string Id,
    string ShopLabel,
    string Make,
    string Model,
    int Year,
    string VinSuffix,
    DateTimeOffset CreatedAt,
    string CreatedByUserId
);

/// <summary>
/// Module record with category, inventory suffix, and optional demo vehicle binding.
/// </summary>
public sealed record Module(
    string Id,
    string Category,
    string InventorySuffix,
    string? BoundVehicleId,
    DateTimeOffset CreatedAt,
    string CreatedByUserId
);

/// <summary>
/// Evidence checklist for ownership verification (attestation only, no document storage).
/// </summary>
public sealed record EvidenceChecklist(
    bool PhysicalInspection,
    bool AuthorizationFormSigned,
    bool IdVerifiedInPerson
);

/// <summary>
/// Work order following the 7-stage state machine with strict SoD enforcement.
/// </summary>
public sealed record WorkOrder(
    string Id,
    string VehicleId,
    string ModuleId,
    string Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string CreatedByUserId,
    bool? CompatibilityPassed,
    string? CompatibilityNotes,
    string? OwnershipSubmitterUserId,
    EvidenceChecklist? EvidenceChecklist,
    string? MaskedReferenceSuffix,
    string? OwnershipReviewerUserId,
    string? OwnershipReviewNotes,
    string? ReferralApproverUserId,
    string? ReferralApprovalNotes,
    string? ProviderReferenceSuffix,
    string? ClosedByUserId,
    DateTimeOffset? ClosedAtUtc,
    string? CompatibilityReviewedBy = null
)
{
    public static WorkOrder CreateDraft(string vehicleId, string moduleId, string createdByUserId)
    {
        var now = DateTimeOffset.UtcNow;
        return new WorkOrder(
            Guid.NewGuid().ToString("N"),
            vehicleId,
            moduleId,
            WorkOrderStatus.Draft.ToString(),
            now,
            now,
            createdByUserId,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null
        );
    }

    public WorkOrderStatus GetStatus() => Enum.Parse<WorkOrderStatus>(Status);

    public WorkOrder WithStatus(WorkOrderStatus newStatus, string? updatedBy = null)
    {
        return this with
        {
            Status = newStatus.ToString(),
            UpdatedAt = DateTimeOffset.UtcNow
        };
    }
}

/// <summary>
/// Audit event for immutable trail of all system actions.
/// </summary>
public sealed record AuditEvent(
    string Id,
    DateTimeOffset TimestampUtc,
    string ActingUsername,
    AuditCategory Category,
    string Action,
    string TargetId,
    string Details
);

/// <summary>
/// Complete application data persisted to JSON.
/// </summary>
public sealed class AppData
{
    public List<User> Users { get; set; } = [];
    public List<Vehicle> Vehicles { get; set; } = [];
    public List<Module> Modules { get; set; } = [];
    public List<WorkOrder> WorkOrders { get; set; } = [];
    public List<AuditEvent> AuditEvents { get; set; } = [];
}