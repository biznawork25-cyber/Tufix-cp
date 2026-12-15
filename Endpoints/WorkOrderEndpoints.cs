using Microsoft.AspNetCore.Http.HttpResults;
using TufixCp.Models;
using TufixCp.Services;

namespace TufixCp.Endpoints;

public static class WorkOrderEndpoints
{
    public static void MapWorkOrderEndpoints(this IEndpointRouteBuilder app, JsonStore store)
    {
        var woGroup = app.MapGroup("/api/work-orders").RequireAuthorization();

        woGroup.MapGet("", async (HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (!CanManageRecords(actor) && actor.Role != UserRole.Reviewer)
                return Results.Problem("Technician, Reviewer, or Administrator role required.", statusCode: 403);

            var workOrders = await store.ReadAsync(data => data.WorkOrders
                .OrderByDescending(w => w.CreatedAt)
                .ToArray());
            return Results.Ok(workOrders);
        });

        woGroup.MapPost("", async (CreateWorkOrderRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (!CanManageRecords(actor))
                return Results.Problem("Technician or Administrator role required.", statusCode: 403);

            var errors = new Dictionary<string, string[]>();
            AddTextError(errors, "summary", request.Summary, 5, 240);

            var linksExist = await store.ReadAsync(data =>
                data.Vehicles.Any(v => v.Id == request.VehicleId) &&
                data.Modules.Any(m => m.Id == request.ModuleId));
            if (!linksExist)
                errors["vehicleId"] = ["Select an existing vehicle and module."];

            if (errors.Count > 0)
                return Results.ValidationProblem(errors);

            var workOrder = WorkOrder.CreateDraft(request.VehicleId!, request.ModuleId!, actor.Id);
            await store.UpdateAsync(data =>
            {
                data.WorkOrders.Add(workOrder);
                AuditLogger.LogWorkOrderCreated(data, actor, workOrder);
                return true;
            });

            return Results.Created($"/api/work-orders/{workOrder.Id}", workOrder);
        });

        // Start compatibility review: Draft -> PendingCompatibility
        woGroup.MapPatch("/{id}/start-compatibility", async (string id, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (!CanManageRecords(actor))
                return Results.Problem("Technician or Administrator role required.", statusCode: 403);

            return await ExecuteTransition(store, id, actor, WorkOrderStatus.PendingCompatibility);
        });

        // Record compatibility: PendingCompatibility -> PendingOwnership OR BlockedIncompatible
        woGroup.MapPost("/{id}/compatibility", async (string id, CompatibilityRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (!CanManageRecords(actor))
                return Results.Problem("Technician or Administrator role required.", statusCode: 403);

            if (!ValidationHelpers.IsValidTextLength(request.Notes, 1, 240))
                return Results.BadRequest(new { error = "Compatibility notes required (1-240 characters)." });

            var targetStatus = request.Compatible ? WorkOrderStatus.PendingOwnership : WorkOrderStatus.BlockedIncompatible;
            return await ExecuteTransition(store, id, actor, targetStatus, request.Notes);
        });

        // Submit ownership evidence: PendingOwnership -> PendingOwnershipReview
        woGroup.MapPost("/{id}/ownership", async (string id, OwnershipRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (!CanManageRecords(actor))
                return Results.Problem("Technician or Administrator role required.", statusCode: 403);

            if (!ValidationHelpers.IsValidDocumentType(request.DocumentType) ||
                !ValidationHelpers.IsValidFourCharSuffix(request.ReferenceSuffix) ||
                request.Evidence is null ||
                !request.Evidence.PhysicalInspection || !request.Evidence.AuthorizationFormSigned || !request.Evidence.IdVerifiedInPerson ||
                !ValidationHelpers.IsValidTextLength(request.Notes, 5, 240))
            {
                return Results.BadRequest(new { error = "Complete all evidence checks, provide 4-char reference suffix, document type, and notes (5-240 chars)." });
            }

            var evidence = new EvidenceChecklist(
                request.Evidence.PhysicalInspection,
                request.Evidence.AuthorizationFormSigned,
                request.Evidence.IdVerifiedInPerson
            );

            return await ExecuteTransition(store, id, actor, WorkOrderStatus.PendingOwnershipReview,
                request.Notes, evidence, ValidationHelpers.ToUpperSuffix(request.ReferenceSuffix));
        });

        // Review ownership: PendingOwnershipReview -> PendingReferralApproval OR OwnershipRejected
        woGroup.MapPost("/{id}/ownership-review", async (string id, OwnershipReviewRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (actor.Role is not UserRole.Administrator and not UserRole.Reviewer)
                return Results.Problem("Reviewer or Administrator role required.", statusCode: 403);

            if (!ValidationHelpers.IsValidTextLength(request.Notes, 5, 240) ||
                (request.Decision != "approve" && request.Decision != "reject"))
            {
                return Results.BadRequest(new { error = "Decision must be 'approve' or 'reject' with notes (5-240 chars)." });
            }

            var targetStatus = request.Decision == "approve" ? WorkOrderStatus.PendingReferralApproval : WorkOrderStatus.OwnershipRejected;
            return await ExecuteTransition(store, id, actor, targetStatus, request.Notes);
        });

        // Approve referral: PendingReferralApproval -> ApprovedForReferral (SoD: distinct third party)
        woGroup.MapPost("/{id}/approve-referral", async (string id, ApprovalRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (actor.Role is not UserRole.Administrator and not UserRole.Reviewer)
                return Results.Problem("Reviewer or Administrator role required.", statusCode: 403);

            if (!ValidationHelpers.IsValidTextLength(request.Notes, 5, 240))
                return Results.BadRequest(new { error = "Approval rationale required (5-240 characters)." });

            return await ExecuteTransition(store, id, actor, WorkOrderStatus.ApprovedForReferral, request.Notes);
        });

        // Record provider referral: ApprovedForReferral -> Referred
        woGroup.MapPost("/{id}/refer", async (string id, ReferralRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (!CanManageRecords(actor))
                return Results.Problem("Technician or Administrator role required.", statusCode: 403);

            if (string.IsNullOrWhiteSpace(request.ProviderName) || request.ProviderName.Length > 100 ||
                !ValidationHelpers.IsValidFourCharSuffix(request.ReferenceSuffix))
            {
                return Results.BadRequest(new { error = "Provider name (max 100 chars) and 4-char referral reference suffix required." });
            }

            return await ExecuteTransition(store, id, actor, WorkOrderStatus.Referred,
                providerName: request.ProviderName, referenceSuffix: ValidationHelpers.ToUpperSuffix(request.ReferenceSuffix));
        });

        // Close work order: Referred -> Closed
        woGroup.MapPost("/{id}/close", async (string id, CloseRequest request, HttpContext context) =>
        {
            var actor = (User)context.Items["user"]!;
            if (actor.Role is not UserRole.Administrator and not UserRole.Reviewer)
                return Results.Problem("Reviewer or Administrator role required.", statusCode: 403);

            if (!ValidationHelpers.IsValidTextLength(request.Notes, 5, 240))
                return Results.BadRequest(new { error = "Closure note required (5-240 characters)." });

            return await ExecuteTransition(store, id, actor, WorkOrderStatus.Closed, request.Notes);
        });

    }

    private static bool CanManageRecords(User user) => user.Role is UserRole.Administrator or UserRole.Technician;

    private static async Task<IResult> ExecuteTransition(
        JsonStore store,
        string id,
        User actor,
        WorkOrderStatus targetStatus,
        string? notes = null,
        EvidenceChecklist? evidence = null,
        string? referenceSuffix = null,
        string? providerName = null)
    {
        var result = await store.UpdateAsync(data =>
        {
            var index = data.WorkOrders.FindIndex(w => w.Id == id);
            if (index < 0) return (Success: false, Error: "Work order not found.", UpdatedOrder: (WorkOrder?)null);

            var order = data.WorkOrders[index];
            var transition = WorkflowEngine.Transition(data, order, targetStatus, actor, notes, evidence, referenceSuffix, providerName);

            if (!transition.Success) return (Success: false, Error: transition.Error!, UpdatedOrder: (WorkOrder?)null);

            data.WorkOrders[index] = transition.UpdatedOrder!;

            // Log appropriate audit event
            LogTransition(data, actor, order, targetStatus, notes ?? "");

            return (Success: true, Error: null, UpdatedOrder: transition.UpdatedOrder);
        });

        if (!result.Success) return Results.NotFound(new { error = result.Error });
        if (result.Error is not null) return Results.Conflict(new { error = result.Error });

        return Results.Ok(result.UpdatedOrder);
    }

    private static void LogTransition(AppData data, User actor, WorkOrder order, WorkOrderStatus targetStatus, string notes)
    {
        var fromStatus = order.GetStatus();

        switch (targetStatus)
        {
            case WorkOrderStatus.PendingCompatibility:
                AuditLogger.LogWorkOrderStatusChanged(data, actor, order, fromStatus, targetStatus);
                break;
            case WorkOrderStatus.PendingOwnership:
                AuditLogger.LogCompatibilityRecorded(data, actor, order, true);
                AuditLogger.LogWorkOrderStatusChanged(data, actor, order, fromStatus, targetStatus);
                break;
            case WorkOrderStatus.BlockedIncompatible:
                AuditLogger.LogCompatibilityRecorded(data, actor, order, false);
                AuditLogger.LogWorkOrderStatusChanged(data, actor, order, fromStatus, targetStatus);
                break;
            case WorkOrderStatus.PendingOwnershipReview:
                AuditLogger.LogOwnershipSubmitted(data, actor, order);
                AuditLogger.LogWorkOrderStatusChanged(data, actor, order, fromStatus, targetStatus);
                break;
            case WorkOrderStatus.PendingReferralApproval:
                AuditLogger.LogOwnershipReviewed(data, actor, order, true);
                AuditLogger.LogWorkOrderStatusChanged(data, actor, order, fromStatus, targetStatus);
                break;
            case WorkOrderStatus.OwnershipRejected:
                AuditLogger.LogOwnershipReviewed(data, actor, order, false);
                AuditLogger.LogWorkOrderStatusChanged(data, actor, order, fromStatus, targetStatus);
                break;
            case WorkOrderStatus.ApprovedForReferral:
                AuditLogger.LogReferralApproved(data, actor, order);
                AuditLogger.LogWorkOrderStatusChanged(data, actor, order, fromStatus, targetStatus);
                break;
            case WorkOrderStatus.Referred:
                AuditLogger.LogReferralRecorded(data, actor, order, notes);
                AuditLogger.LogWorkOrderStatusChanged(data, actor, order, fromStatus, targetStatus);
                break;
            case WorkOrderStatus.Closed:
                AuditLogger.LogWorkOrderClosed(data, actor, order);
                AuditLogger.LogWorkOrderStatusChanged(data, actor, order, fromStatus, targetStatus);
                break;
        }
    }

    private static void AddTextError(Dictionary<string, string[]> errors, string field, string? value, int min, int max)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length < min || value.Trim().Length > max)
        {
            errors[field] = [$"Enter between {min} and {max} characters."];
        }
    }

    public sealed record CreateWorkOrderRequest(string? VehicleId, string? ModuleId, string? Summary);
    public sealed record CompatibilityRequest(bool Compatible, string? Notes);
    public sealed record EvidenceRequest(bool PhysicalInspection, bool AuthorizationFormSigned, bool IdVerifiedInPerson);
    public sealed record OwnershipRequest(string? DocumentType, string? ReferenceSuffix, EvidenceRequest? Evidence, string? Notes);
    public sealed record OwnershipReviewRequest(string Decision, string? Notes);
    public sealed record ApprovalRequest(string? Notes);
    public sealed record ReferralRequest(string? ProviderName, string? ReferenceSuffix);
    public sealed record CloseRequest(string? Notes);
}