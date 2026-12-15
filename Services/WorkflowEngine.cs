using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Services;

/// <summary>
/// Enforces the 7-stage work order state machine with strict Separation of Duties rules.
/// </summary>
public static class WorkflowEngine
{
    /// <summary>
    /// Validates and executes a workflow state transition.
    /// Returns (success, errorMessage, updatedWorkOrder)
    /// </summary>
    public static (bool Success, string? Error, WorkOrder? UpdatedOrder) Transition(
        AppData data,
        WorkOrder order,
        WorkOrderStatus targetStatus,
        User actingUser,
        string? notes = null,
        EvidenceChecklist? evidence = null,
        string? referenceSuffix = null,
        string? providerName = null)
    {
        var currentStatus = order.GetStatus();

        // Define allowed transitions with role and SoD requirements
        var transition = GetTransition(currentStatus, targetStatus);
        if (transition is null)
        {
            return (false, $"Invalid transition from {currentStatus} to {targetStatus}.", null);
        }

        // Check role authorization
        if (!transition.AllowedRoles.Contains(actingUser.Role))
        {
            return (false, $"Your role ({actingUser.Role}) cannot perform this transition.", null);
        }

        // Check Separation of Duties
        var sodCheck = CheckSeparationOfDuties(data, order, actingUser, targetStatus);
        if (!sodCheck.Success)
        {
            return (false, sodCheck.Error!, null);
        }

        // Validate preconditions
        var preconditionCheck = CheckPreconditions(data, order, targetStatus, notes, evidence, referenceSuffix, providerName);
        if (!preconditionCheck.Success)
        {
            return (false, preconditionCheck.Error!, null);
        }

        // Execute transition
        var updatedOrder = ApplyTransition(order, targetStatus, actingUser, notes, evidence, referenceSuffix, providerName);
        return (true, null, updatedOrder);
    }

    private static TransitionRule? GetTransition(WorkOrderStatus from, WorkOrderStatus to)
    {
        var rules = new[]
        {
            // Draft -> PendingCompatibility (Technician/Admin creates)
            new TransitionRule(WorkOrderStatus.Draft, WorkOrderStatus.PendingCompatibility,
                [UserRole.Technician, UserRole.Administrator]),

            // PendingCompatibility -> PendingOwnership (Technician/Admin records compatible)
            new TransitionRule(WorkOrderStatus.PendingCompatibility, WorkOrderStatus.PendingOwnership,
                [UserRole.Technician, UserRole.Administrator],
                requiresCompatible: true),

            // PendingCompatibility -> BlockedIncompatible (Technician/Admin records incompatible)
            new TransitionRule(WorkOrderStatus.PendingCompatibility, WorkOrderStatus.BlockedIncompatible,
                [UserRole.Technician, UserRole.Administrator],
                requiresIncompatible: true),

            // PendingOwnership -> PendingOwnershipReview (Technician/Admin submits evidence)
            new TransitionRule(WorkOrderStatus.PendingOwnership, WorkOrderStatus.PendingOwnershipReview,
                [UserRole.Technician, UserRole.Administrator],
                requiresEvidence: true),

            // PendingOwnershipReview -> PendingReferralApproval (Reviewer/Admin approves ownership)
            new TransitionRule(WorkOrderStatus.PendingOwnershipReview, WorkOrderStatus.PendingReferralApproval,
                [UserRole.Reviewer, UserRole.Administrator],
                requiresOwnershipApproval: true),

            // PendingOwnershipReview -> OwnershipRejected (Reviewer/Admin rejects ownership)
            new TransitionRule(WorkOrderStatus.PendingOwnershipReview, WorkOrderStatus.OwnershipRejected,
                [UserRole.Reviewer, UserRole.Administrator],
                requiresOwnershipRejection: true),

            // PendingReferralApproval -> ApprovedForReferral (Reviewer/Admin approves referral - SoD: distinct third party)
            new TransitionRule(WorkOrderStatus.PendingReferralApproval, WorkOrderStatus.ApprovedForReferral,
                [UserRole.Reviewer, UserRole.Administrator],
                requiresReferralApproval: true),

            // ApprovedForReferral -> Referred (Technician/Admin records provider referral)
            new TransitionRule(WorkOrderStatus.ApprovedForReferral, WorkOrderStatus.Referred,
                [UserRole.Technician, UserRole.Administrator],
                requiresProviderReferral: true),

            // Referred -> Closed (Reviewer/Admin closes)
            new TransitionRule(WorkOrderStatus.Referred, WorkOrderStatus.Closed,
                [UserRole.Reviewer, UserRole.Administrator])
        };

        return rules.FirstOrDefault(r => r.From == from && r.To == to);
    }

    private static (bool Success, string? Error) CheckSeparationOfDuties(
        AppData data,
        WorkOrder order,
        User actingUser,
        WorkOrderStatus targetStatus)
    {
        // SoD Rule 1: Ownership reviewer cannot be the submitter
        if (targetStatus == WorkOrderStatus.PendingReferralApproval || targetStatus == WorkOrderStatus.OwnershipRejected)
        {
            if (order.OwnershipSubmitterUserId == actingUser.Id)
            {
                return (false, "Separation of Duties: You cannot review your own ownership evidence submission.");
            }
        }

        // SoD Rule 2: Referral approver must be distinct from creator AND ownership reviewer
        if (targetStatus == WorkOrderStatus.ApprovedForReferral)
        {
            if (order.CreatedByUserId == actingUser.Id)
            {
                return (false, "Separation of Duties: The work order creator cannot approve the referral.");
            }
            if (order.OwnershipReviewerUserId == actingUser.Id)
            {
                return (false, "Separation of Duties: The ownership reviewer cannot approve the referral. A distinct third party is required.");
            }
        }

        return (true, null);
    }

    private static (bool Success, string? Error) CheckPreconditions(
        AppData data,
        WorkOrder order,
        WorkOrderStatus targetStatus,
        string? notes,
        EvidenceChecklist? evidence,
        string? referenceSuffix,
        string? providerName)
    {
        return targetStatus switch
        {
            WorkOrderStatus.PendingOwnership => order.CompatibilityPassed == true
                ? (true, null)
                : (false, "Compatibility must be confirmed before submitting ownership evidence."),

            WorkOrderStatus.PendingOwnershipReview => evidence is not null && evidence.PhysicalInspection &&
                evidence.AuthorizationFormSigned && evidence.IdVerifiedInPerson &&
                !string.IsNullOrWhiteSpace(referenceSuffix) && referenceSuffix.Length == 4 &&
                !string.IsNullOrWhiteSpace(notes) && notes.Length >= 5 && notes.Length <= 240
                ? (true, null)
                : (false, "Complete evidence checklist, 4-character reference suffix, and note (5-240 chars) required."),

            WorkOrderStatus.PendingReferralApproval => !string.IsNullOrWhiteSpace(notes) && notes.Length >= 5 && notes.Length <= 240
                ? (true, null)
                : (false, "Approval rationale (5-240 characters) required."),

            WorkOrderStatus.OwnershipRejected => !string.IsNullOrWhiteSpace(notes) && notes.Length >= 5 && notes.Length <= 240
                ? (true, null)
                : (false, "Rejection rationale (5-240 characters) required."),

            WorkOrderStatus.ApprovedForReferral => !string.IsNullOrWhiteSpace(notes) && notes.Length >= 5 && notes.Length <= 240
                ? (true, null)
                : (false, "Referral approval rationale (5-240 characters) required."),

            WorkOrderStatus.Referred => !string.IsNullOrWhiteSpace(providerName) && providerName.Length <= 100 &&
                !string.IsNullOrWhiteSpace(referenceSuffix) && referenceSuffix.Length == 4
                ? (true, null)
                : (false, "Provider name (max 100 chars) and 4-character referral reference suffix required."),

            WorkOrderStatus.Closed => !string.IsNullOrWhiteSpace(notes) && notes.Length >= 5 && notes.Length <= 240
                ? (true, null)
                : (false, "Closure note (5-240 characters) required."),

            _ => (true, null)
        };
    }

    private static WorkOrder ApplyTransition(
        WorkOrder order,
        WorkOrderStatus targetStatus,
        User actingUser,
        string? notes,
        EvidenceChecklist? evidence,
        string? referenceSuffix,
        string? providerName)
    {
        var now = DateTimeOffset.UtcNow;

        return targetStatus switch
        {
            WorkOrderStatus.PendingCompatibility => order with
            {
                Status = targetStatus.ToString(),
                UpdatedAt = now
            },

            WorkOrderStatus.PendingOwnership => order with
            {
                Status = targetStatus.ToString(),
                CompatibilityPassed = true,
                CompatibilityNotes = notes,
                CompatibilityReviewedBy = actingUser.Id,
                UpdatedAt = now
            },

            WorkOrderStatus.BlockedIncompatible => order with
            {
                Status = targetStatus.ToString(),
                CompatibilityPassed = false,
                CompatibilityNotes = notes,
                CompatibilityReviewedBy = actingUser.Id,
                UpdatedAt = now
            },

            WorkOrderStatus.PendingOwnershipReview => order with
            {
                Status = targetStatus.ToString(),
                OwnershipSubmitterUserId = actingUser.Id,
                EvidenceChecklist = evidence,
                MaskedReferenceSuffix = referenceSuffix?.ToUpperInvariant(),
                UpdatedAt = now
            },

            WorkOrderStatus.PendingReferralApproval => order with
            {
                Status = targetStatus.ToString(),
                OwnershipReviewerUserId = actingUser.Id,
                OwnershipReviewNotes = notes,
                UpdatedAt = now
            },

            WorkOrderStatus.OwnershipRejected => order with
            {
                Status = targetStatus.ToString(),
                OwnershipReviewerUserId = actingUser.Id,
                OwnershipReviewNotes = notes,
                UpdatedAt = now
            },

            WorkOrderStatus.ApprovedForReferral => order with
            {
                Status = targetStatus.ToString(),
                ReferralApproverUserId = actingUser.Id,
                ReferralApprovalNotes = notes,
                UpdatedAt = now
            },

            WorkOrderStatus.Referred => order with
            {
                Status = targetStatus.ToString(),
                ProviderReferenceSuffix = referenceSuffix?.ToUpperInvariant(),
                UpdatedAt = now
            },

            WorkOrderStatus.Closed => order with
            {
                Status = targetStatus.ToString(),
                ClosedByUserId = actingUser.Id,
                ClosedAtUtc = now,
                UpdatedAt = now
            },

            _ => order
        };
    }

    private sealed record TransitionRule(
        WorkOrderStatus From,
        WorkOrderStatus To,
        UserRole[] AllowedRoles,
        bool requiresCompatible = false,
        bool requiresIncompatible = false,
        bool requiresEvidence = false,
        bool requiresOwnershipApproval = false,
        bool requiresOwnershipRejection = false,
        bool requiresReferralApproval = false,
        bool requiresProviderReferral = false);
}