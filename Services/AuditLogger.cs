using TufixCp.Models;

namespace TufixCp.Services;

/// <summary>
/// Immutable audit trail logger with automatic event trimming.
/// </summary>
public static class AuditLogger
{
    private const int MaxAuditEvents = 2000;

    public static void Log(AppData data, AuditCategory category, string action, string targetId, User actingUser, string details = "")
    {
        var auditEvent = new AuditEvent(
            Guid.NewGuid().ToString("N"),
            DateTimeOffset.UtcNow,
            actingUser.Username,
            category,
            action,
            targetId,
            details
        );

        data.AuditEvents.Add(auditEvent);

        // Trim old events to prevent unbounded growth
        if (data.AuditEvents.Count > MaxAuditEvents)
        {
            data.AuditEvents.RemoveRange(0, data.AuditEvents.Count - MaxAuditEvents);
        }
    }

    public static void LogAccountCreated(AppData data, User actingUser, User createdUser)
        => Log(data, AuditCategory.Account, "created", createdUser.Id, actingUser, $"Role: {createdUser.Role}");

    public static void LogAccountUpdated(AppData data, User actingUser, User targetUser, string changes)
        => Log(data, AuditCategory.Account, "updated", targetUser.Id, actingUser, changes);

    public static void LogAccountDisabled(AppData data, User actingUser, User targetUser)
        => Log(data, AuditCategory.Account, "disabled", targetUser.Id, actingUser);

    public static void LogAccountEnabled(AppData data, User actingUser, User targetUser)
        => Log(data, AuditCategory.Account, "enabled", targetUser.Id, actingUser);

    public static void LogPasswordChanged(AppData data, User actingUser)
        => Log(data, AuditCategory.Account, "password-changed", actingUser.Id, actingUser);

    public static void LogSetupCompleted(AppData data, User adminUser)
        => Log(data, AuditCategory.Account, "bootstrap", adminUser.Id, adminUser, "Initial administrator account created");

    public static void LogVehicleCreated(AppData data, User actingUser, Vehicle vehicle)
        => Log(data, AuditCategory.Vehicle, "created", vehicle.Id, actingUser, $"{vehicle.ShopLabel} {vehicle.Make} {vehicle.Model} {vehicle.Year}");

    public static void LogModuleCreated(AppData data, User actingUser, Module module)
        => Log(data, AuditCategory.Module, "created", module.Id, actingUser, $"{module.Category} {module.InventorySuffix}");

    public static void LogWorkOrderCreated(AppData data, User actingUser, WorkOrder workOrder)
        => Log(data, AuditCategory.Workflow, "created", workOrder.Id, actingUser);

    public static void LogWorkOrderStatusChanged(AppData data, User actingUser, WorkOrder workOrder, WorkOrderStatus fromStatus, WorkOrderStatus toStatus)
        => Log(data, AuditCategory.Workflow, "status-changed", workOrder.Id, actingUser, $"{fromStatus} → {toStatus}");

    public static void LogCompatibilityRecorded(AppData data, User actingUser, WorkOrder workOrder, bool compatible)
        => Log(data, AuditCategory.Workflow, "compatibility-recorded", workOrder.Id, actingUser, compatible ? "compatible" : "incompatible");

    public static void LogOwnershipSubmitted(AppData data, User actingUser, WorkOrder workOrder)
        => Log(data, AuditCategory.Evidence, "ownership-submitted", workOrder.Id, actingUser);

    public static void LogOwnershipReviewed(AppData data, User actingUser, WorkOrder workOrder, bool approved)
        => Log(data, AuditCategory.Evidence, approved ? "ownership-approved" : "ownership-rejected", workOrder.Id, actingUser);

    public static void LogReferralApproved(AppData data, User actingUser, WorkOrder workOrder)
        => Log(data, AuditCategory.Referral, "referral-approved", workOrder.Id, actingUser);

    public static void LogReferralRecorded(AppData data, User actingUser, WorkOrder workOrder, string providerName)
        => Log(data, AuditCategory.Referral, "referral-recorded", workOrder.Id, actingUser, providerName);

    public static void LogWorkOrderClosed(AppData data, User actingUser, WorkOrder workOrder)
        => Log(data, AuditCategory.Workflow, "closed", workOrder.Id, actingUser);

    public static void LogSimulationRun(AppData data, User actingUser, string vehicleId, string moduleId, string result)
        => Log(data, AuditCategory.Simulator, "simulation-run", $"{vehicleId}/{moduleId}", actingUser, result);

    public static void LogFailedLogin(AppData data, string username, string ipAddress)
        => Log(data, AuditCategory.Account, "login-failed", username, new User("", username, UserRole.Technician, "", "", false, false, 0, null, DateTimeOffset.UtcNow), $"IP: {ipAddress}");

    public static void LogLockoutApplied(AppData data, string username, string ipAddress)
        => Log(data, AuditCategory.Account, "lockout-applied", username, new User("", username, UserRole.Technician, "", "", false, false, 0, null, DateTimeOffset.UtcNow), $"IP: {ipAddress}");
}