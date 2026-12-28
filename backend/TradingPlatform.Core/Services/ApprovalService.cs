using AutoMapper;
using Microsoft.Extensions.Logging;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Services;

/// <summary>
/// Service implementation for approval workflow management.
/// Single responsibility: handle approval, rejection, and workflow operations for admin requests.
/// Calls InstrumentService or UserApprovalHandler to execute approved actions.
/// Maintains comprehensive audit logging for compliance.
/// </summary>
public sealed class ApprovalService : IApprovalService
{
    private const int MaxCommentLength = 2000;

    private readonly IAdminRequestRepository _adminRequestRepository;
    private readonly IAuditService _auditService;
    private readonly IInstrumentRepository _instrumentRepository;
    private readonly IAdminAuthRepository _adminAuthRepository;
    private readonly IUserApprovalHandler _userApprovalHandler;
    private readonly ITransactionManager _transactionManager;
    private readonly IMapper _mapper;
    private readonly ILogger<ApprovalService> _logger;

    public ApprovalService(
        IAdminRequestRepository adminRequestRepository,
        IAuditService auditService,
        IInstrumentRepository instrumentRepository,
        IAdminAuthRepository adminAuthRepository,
        IUserApprovalHandler userApprovalHandler,
        ITransactionManager transactionManager,
        IMapper mapper,
        ILogger<ApprovalService> logger)
    {
        _adminRequestRepository = adminRequestRepository;
        _auditService = auditService;
        _instrumentRepository = instrumentRepository;
        _adminAuthRepository = adminAuthRepository;
        _userApprovalHandler = userApprovalHandler;
        _transactionManager = transactionManager;
        _mapper = mapper;
        _logger = logger;
    }

    // ===== RETRIEVAL OPERATIONS =====

    public async Task<IEnumerable<AdminRequestDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Retrieving all admin requests");

        var requests = await _adminRequestRepository.GetPagedAsync(1, 1000, cancellationToken);
        var dtos = requests.Items.Select(_mapper.Map<AdminRequestDto>);

        return dtos;
    }

    public async Task<IEnumerable<AdminRequestDto>> GetPendingAsync(CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Retrieving pending admin requests");

        var requests = await _adminRequestRepository.GetPendingAsync(cancellationToken);
        var dtos = requests.Select(_mapper.Map<AdminRequestDto>);

        return dtos;
    }

    public async Task<AdminRequestDto> GetByIdAsync(Guid requestId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Retrieving admin request {RequestId}", requestId);

        var request = await _adminRequestRepository.GetByIdAsync(requestId, cancellationToken)
            ?? throw new InvalidOperationException($"Admin request with ID {requestId} not found");

        return _mapper.Map<AdminRequestDto>(request);
    }

    public async Task<IReadOnlyList<AdminRequestCommentDto>> GetCommentsAsync(
        Guid requestId,
        CancellationToken cancellationToken = default)
    {
        if (await _adminRequestRepository.GetByIdAsync(requestId, cancellationToken) is null)
            throw new KeyNotFoundException($"Admin request with ID {requestId} not found.");

        var comments = await _adminRequestRepository.GetCommentsAsync(requestId, cancellationToken);
        return comments.Select(MapCommentDto).ToArray();
    }

    // ===== APPROVAL/REJECTION OPERATIONS =====

    public async Task<AdminRequestDto> ApproveAsync(
        Guid requestId,
        Guid approvedByAdminId,
        IInstrumentService instrumentService,
        CancellationToken cancellationToken = default,
        string? decisionComment = null)
    {
        var transactionStarted = false;
        string? failureTargetType = null;
        Guid? failureTargetId = null;
        var failureErrorCode = "ADMIN_REQUEST_APPROVAL_FAILED";
        try
        {
            _logger.LogInformation(
                "Processing approval for request {RequestId} by admin {AdminId}",
                requestId,
                approvedByAdminId);

            // Get the pending request
            var request = await _adminRequestRepository.GetByIdAsync(requestId, cancellationToken)
                ?? throw new InvalidOperationException($"Admin request with ID {requestId} not found");

            // Validate request is pending
            if (request.Status != AdminRequestStatus.Pending)
                throw new InvalidOperationException($"Cannot approve a request with status '{request.Status}'");

            // Prevent self-approval with role-based exception
            // Rule: Regular admin cannot approve own request, SuperAdmin CAN approve own request
            if (request.RequestedByAdminId == approvedByAdminId)
            {
                var isSuperAdmin = await _adminAuthRepository.IsUserSuperAdminAsync(approvedByAdminId, cancellationToken);
                if (!isSuperAdmin)
                {
                    throw new InvalidOperationException("An admin cannot approve their own request");
                }
            }

            failureTargetType = request.EntityType;
            failureTargetId = request.EntityId;
            await _transactionManager.BeginTransactionAsync(cancellationToken);
            transactionStarted = true;

            // Dispatch execution based on entity type
            InstrumentDto? executedInstrument = null;
            try
            {
                if (request.EntityType == "Instrument")
                {
                    _logger.LogInformation("📋 [APPROVE] Executing INSTRUMENT action {Action} on entity {EntityId}", request.Action, request.EntityId);
                    executedInstrument = await ExecuteInstrumentActionAsync(
                        request,
                        approvedByAdminId,
                        instrumentService,
                        cancellationToken);
                    _logger.LogInformation("✅ [APPROVE] INSTRUMENT action {Action} executed successfully", request.Action);
                }
                else if (request.EntityType == "User")
                {
                    _logger.LogInformation("👤 [APPROVE] Executing USER action {Action} on entity {EntityId}", request.Action, request.EntityId);
                    await ExecuteUserActionAsync(
                        request,
                        approvedByAdminId,
                        cancellationToken);
                    _logger.LogInformation("✅ [APPROVE] USER action {Action} executed successfully", request.Action);
                }
                else
                {
                    throw new InvalidOperationException($"Unsupported entity type: {request.EntityType}");
                }
            }
            catch
            {
                failureErrorCode = "ADMIN_REQUEST_EXECUTION_FAILED";
                throw;
            }

            if (!string.IsNullOrWhiteSpace(decisionComment))
            {
                await AddDecisionCommentAsync(
                    requestId,
                    approvedByAdminId,
                    decisionComment,
                    AdminRequestCommentKind.Approval,
                    cancellationToken);
            }

            // Update the admin request status to Approved
            var approvedRequest = request with
            {
                Status = AdminRequestStatus.Approved,
                ApprovedByAdminId = approvedByAdminId,
                ApprovedAtUtc = DateTimeOffset.UtcNow
            };

            await _adminRequestRepository.UpdateAsync(approvedRequest, cancellationToken);

            // Log the approval with full details
            await _auditService.LogAdminActionAsync(
                new AdminAuditEvent(
                    approvedByAdminId,
                    AdminAuditAction.AdminRequestApproved,
                    AuditOutcome.Succeeded,
                    TargetType: request.EntityType,
                    TargetId: request.EntityId,
                    RequestId: requestId,
                    Details: new { action = request.Action }),
                cancellationToken);

            // Also log the entity-specific change (not needed for Delete since entity is removed)
            if (request.Action != AdminRequestActionType.Delete && executedInstrument is not null)
            {
                await _auditService.LogAdminActionAsync(
                    new AdminAuditEvent(
                        approvedByAdminId,
                        AdminAuditAction.SensitiveOperationPerformed,
                        AuditOutcome.Succeeded,
                        TargetType: request.EntityType,
                        TargetId: request.EntityId,
                        RequestId: requestId,
                        Details: new { action = request.Action, nowBlocked = executedInstrument.IsBlocked }),
                    cancellationToken);
            }

            await _adminRequestRepository.SaveChangesAsync(cancellationToken);
            var response = _mapper.Map<AdminRequestDto>(approvedRequest);
            await _transactionManager.CommitAsync(cancellationToken);
            transactionStarted = false;

            _logger.LogInformation(
                "Request {RequestId} approved successfully. Entity {EntityType} {EntityId} action '{Action}' executed",
                requestId,
                request.EntityType,
                request.EntityId ?? Guid.Empty,
                request.Action);

            return response;
        }
        catch (Exception)
        {
            if (transactionStarted)
                await _transactionManager.RollbackAsync(cancellationToken);

            await LogAdminFailureAsync(
                approvedByAdminId,
                AdminAuditAction.AdminRequestApproved,
                failureErrorCode,
                requestId,
                failureTargetType,
                failureTargetId);
            throw;
        }
    }

    /// <summary>
    /// Execute an approved action on an Instrument entity
    /// </summary>
    private async Task<InstrumentDto> ExecuteInstrumentActionAsync(
        AdminRequest request,
        Guid approvedByAdminId,
        IInstrumentService instrumentService,
        CancellationToken cancellationToken)
    {
        // For CREATE action, EntityId is null (entity doesn't exist yet)
        // For other actions, EntityId must exist
        if (request.Action != AdminRequestActionType.Create && request.EntityId == null)
        {
            throw new InvalidOperationException($"Cannot execute {request.Action} action without an entity ID");
        }

        InstrumentDto result;

        switch (request.Action)
        {
            case AdminRequestActionType.Create:
                result = await instrumentService.ExecuteApprovedCreateAsync(
                    request.Id,
                    request.PayloadJson,
                    request.RequestedByAdminId,
                    cancellationToken);
                break;

            case AdminRequestActionType.Update:
                result = await instrumentService.ExecuteApprovedUpdateAsync(
                    request.EntityId!.Value,
                    request.PayloadJson,
                    cancellationToken);
                break;

            case AdminRequestActionType.Block:
                result = await instrumentService.ExecuteApprovedBlockAsync(
                    request.EntityId!.Value,
                    cancellationToken);
                break;

            case AdminRequestActionType.Unblock:
                result = await instrumentService.ExecuteApprovedUnblockAsync(
                    request.EntityId!.Value,
                    cancellationToken);
                break;

            case AdminRequestActionType.Delete:
                await instrumentService.ExecuteApprovedDeleteAsync(
                    request.EntityId!.Value,
                    cancellationToken);
                // Return empty DTO for delete
                result = new InstrumentDto(
                    Id: request.EntityId!.Value,
                    Symbol: "DELETED",
                    Name: "DELETED",
                    Description: string.Empty,
                    Type: string.Empty,
                    Pillar: string.Empty,
                    BaseCurrency: string.Empty,
                    QuoteCurrency: string.Empty,
                    Status: "Deleted",
                    IsBlocked: false,
                    CreatedBy: Guid.Empty,
                    CreatedAtUtc: DateTimeOffset.UtcNow);
                break;

            case AdminRequestActionType.RequestApproval:
                result = await instrumentService.ApproveAsync(
                    request.EntityId!.Value,
                    approvedByAdminId,
                    cancellationToken);
                break;

            default:
                throw new InvalidOperationException($"Unknown action type: {request.Action}");
        }

        return result;
    }

    public async Task<AdminRequestDto> RejectAsync(
        Guid requestId,
        Guid rejectedByAdminId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        var transactionStarted = false;
        try
        {
            _logger.LogInformation(
                "Processing rejection for request {RequestId} by admin {AdminId}",
                requestId,
                rejectedByAdminId);

            // Get the pending request
            var request = await _adminRequestRepository.GetByIdAsync(requestId, cancellationToken)
                ?? throw new InvalidOperationException($"Admin request with ID {requestId} not found");

            // Validate request is pending
            if (request.Status != AdminRequestStatus.Pending)
                throw new InvalidOperationException($"Cannot reject a request with status '{request.Status}'");

            var normalizedReason = ValidateCommentText(reason);
            if (normalizedReason.Length < 10)
                throw new ArgumentException(
                    "Rejection reason must be at least 10 characters long.",
                    nameof(reason));

            await _transactionManager.BeginTransactionAsync(cancellationToken);
            transactionStarted = true;

            // Update request status to rejected
            var rejectedRequest = request with
            {
                Status = AdminRequestStatus.Rejected,
                ApprovedByAdminId = rejectedByAdminId,
                ApprovedAtUtc = DateTimeOffset.UtcNow
            };

            await AddDecisionCommentAsync(
                requestId,
                rejectedByAdminId,
                normalizedReason,
                AdminRequestCommentKind.Rejection,
                cancellationToken);

            await _adminRequestRepository.UpdateAsync(rejectedRequest, cancellationToken);

            // Log the rejection
            await _auditService.LogAdminActionAsync(
                new AdminAuditEvent(
                    rejectedByAdminId,
                    AdminAuditAction.AdminRequestRejected,
                    AuditOutcome.Succeeded,
                    TargetType: request.EntityType,
                    TargetId: request.EntityId,
                    RequestId: requestId,
                    Details: new { action = request.Action }),
                cancellationToken);
            await _adminRequestRepository.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Request {RequestId} rejected successfully",
                requestId);

            var response = _mapper.Map<AdminRequestDto>(rejectedRequest);
            await _transactionManager.CommitAsync(cancellationToken);
            transactionStarted = false;
            return response;
        }
        catch (Exception)
        {
            if (transactionStarted)
                await _transactionManager.RollbackAsync(cancellationToken);

            await LogAdminFailureAsync(
                rejectedByAdminId,
                AdminAuditAction.AdminRequestRejected,
                "ADMIN_REQUEST_REJECTION_FAILED",
                requestId,
                null,
                null);
            throw;
        }
    }

    public async Task<AdminRequestCommentDto> AddCommentAsync(
        Guid requestId,
        Guid adminId,
        string commentText,
        CancellationToken cancellationToken = default)
    {
        var transactionStarted = false;
        try
        {
            var request = await _adminRequestRepository.GetByIdAsync(requestId, cancellationToken)
                ?? throw new KeyNotFoundException($"Admin request with ID {requestId} not found.");
            if (request.Status != AdminRequestStatus.Pending)
                throw new InvalidOperationException("Comments can only be added to pending requests.");

            var normalizedText = ValidateCommentText(commentText);
            await _transactionManager.BeginTransactionAsync(cancellationToken);
            transactionStarted = true;

            var comment = new AdminRequestComment(
                Guid.NewGuid(),
                requestId,
                adminId,
                normalizedText,
                AdminRequestCommentKind.Discussion,
                DateTimeOffset.UtcNow);

            await _adminRequestRepository.AddCommentAsync(comment, cancellationToken);
            await _auditService.LogAdminActionAsync(
                new AdminAuditEvent(
                    adminId,
                    AdminAuditAction.AdminRequestCommentAdded,
                    AuditOutcome.Succeeded,
                    TargetType: request.EntityType,
                    TargetId: request.EntityId,
                    RequestId: requestId,
                    Details: new { commentLength = normalizedText.Length, request.Status }),
                cancellationToken);
            await _adminRequestRepository.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Comment added to request {RequestId}",
                requestId);

            var savedComment = (await _adminRequestRepository.GetCommentsAsync(requestId, cancellationToken))
                .Single(item => item.Id == comment.Id);
            var response = MapCommentDto(savedComment);
            await _transactionManager.CommitAsync(cancellationToken);
            transactionStarted = false;
            return response;
        }
        catch (Exception)
        {
            if (transactionStarted)
                await _transactionManager.RollbackAsync(cancellationToken);

            await LogAdminFailureAsync(
                adminId,
                AdminAuditAction.AdminRequestCommentAdded,
                "ADMIN_REQUEST_COMMENT_FAILED",
                requestId,
                null,
                null);
            throw;
        }
    }

    private async Task AddDecisionCommentAsync(
        Guid requestId,
        Guid adminId,
        string text,
        AdminRequestCommentKind kind,
        CancellationToken cancellationToken)
    {
        var normalizedText = ValidateCommentText(text);
        await _adminRequestRepository.AddCommentAsync(
            new AdminRequestComment(
                Guid.NewGuid(),
                requestId,
                adminId,
                normalizedText,
                kind,
                DateTimeOffset.UtcNow),
            cancellationToken);
    }

    private static string ValidateCommentText(string? text)
    {
        var normalizedText = text?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedText))
            throw new ArgumentException("Comment cannot be empty.", nameof(text));
        if (normalizedText.Length > MaxCommentLength)
            throw new ArgumentException(
                $"Comment cannot exceed {MaxCommentLength} characters.",
                nameof(text));

        return normalizedText;
    }

    private static AdminRequestCommentDto MapCommentDto(AdminRequestComment comment)
        => new(
            comment.Id,
            comment.AdminRequestId,
            comment.AuthorAdminId,
            comment.AuthorUserName
                ?? throw new InvalidOperationException("Comment author username was not loaded."),
            comment.AuthorDisplayName
                ?? throw new InvalidOperationException("Comment author display name was not loaded."),
            comment.Text,
            comment.Kind.ToString(),
            comment.CreatedAtUtc);

    // ===== REQUEST CREATION =====

    public async Task<AdminRequestDto> CreateRequestAsync(
        string entityType,
        Guid? entityId,
        AdminRequestActionType action,
        Guid requestedByAdminId,
        string? reason = null,
        string? payloadJson = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            _logger.LogInformation(
                "Creating approval request for {EntityType} {EntityId}, action {Action} by admin {AdminId}",
                entityType,
                entityId ?? Guid.Empty,
                action,
                requestedByAdminId);

            // Check for existing pending request with same payload (idempotency)
            // For CREATE actions, entityId is null; for others it's the entity being modified
            var existingRequests = await _adminRequestRepository.GetByEntityAsync(entityType, entityId, cancellationToken);
            var existingRequest = existingRequests.FirstOrDefault(r => r.Status == AdminRequestStatus.Pending && r.Action == action);

            if (existingRequest is not null && payloadJson is not null)
            {
                // Compare payloads for idempotency
                if (payloadJson == existingRequest.PayloadJson)
                {
                    _logger.LogInformation(
                        "Idempotent request detected for {EntityType} {EntityId}, action {Action}. Returning existing request {RequestId}",
                        entityType,
                        entityId ?? Guid.Empty,
                        action,
                        existingRequest.Id);

                    return _mapper.Map<AdminRequestDto>(existingRequest);
                }
            }

            // NOTE: Entity validation is handled at the service level (InstrumentService, etc)
            // NOT here. This service only manages the request lifecycle, not entity state.
            // - For CREATE: entityId is null (entity doesn't exist yet)
            // - For UPDATE/DELETE/BLOCK/UNBLOCK: entityId is validated by the calling service

            // Create admin request
            var request = new AdminRequest(
                Id: Guid.NewGuid(),
                EntityType: entityType,
                EntityId: entityId,
                RequestedByAdminId: requestedByAdminId,
                ApprovedByAdminId: null,
                Action: action,
                Reason: reason?.Trim(),
                Status: AdminRequestStatus.Pending,
                CreatedAtUtc: DateTimeOffset.UtcNow,
                ApprovedAtUtc: null,
                PayloadJson: payloadJson);

            await _adminRequestRepository.AddAsync(request, cancellationToken);

            // Log the request creation
            await _auditService.LogAdminActionAsync(
                new AdminAuditEvent(
                    requestedByAdminId,
                    AdminAuditAction.AdminRequestCreated,
                    AuditOutcome.Succeeded,
                    TargetType: entityType,
                    TargetId: entityId,
                    RequestId: request.Id,
                    Details: new { action }),
                cancellationToken);
            await _adminRequestRepository.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Approval request created successfully: {RequestId} for action {Action}",
                request.Id,
                action);

            return _mapper.Map<AdminRequestDto>(request);
        }
        catch (Exception)
        {
            await LogAdminFailureAsync(
                requestedByAdminId,
                AdminAuditAction.AdminRequestCreated,
                "ADMIN_REQUEST_CREATION_FAILED",
                null,
                entityType,
                entityId);
            throw;
        }
    }

    // ===== HELPER METHODS =====

    private Task LogAdminFailureAsync(
        Guid adminId,
        AdminAuditAction action,
        string errorCode,
        Guid? requestId,
        string? targetType,
        Guid? targetId)
        => _auditService.LogAdminActionAsync(
            new AdminAuditEvent(
                adminId,
                action,
                AuditOutcome.Failed,
                TargetType: targetType,
                TargetId: targetId,
                RequestId: requestId,
                ErrorCode: errorCode),
            CancellationToken.None);

    /// <summary>
    /// Execute an approved action on a User entity
    /// Currently supports Delete action
    /// </summary>
    private async Task ExecuteUserActionAsync(
        AdminRequest request,
        Guid approvedByAdminId,
        CancellationToken cancellationToken)
    {
        if (request.EntityId == null)
        {
            throw new InvalidOperationException("Cannot execute user action without an entity ID");
        }

        _logger.LogInformation("👤 [EXECUTE-USER] Starting execution of action {Action} on user {UserId}", request.Action, request.EntityId);

        switch (request.Action)
        {
            case AdminRequestActionType.Delete:
                _logger.LogInformation("🗑️ [EXECUTE-USER] Executing DELETE action on user {UserId} by admin {ApprovedByAdminId}", request.EntityId, approvedByAdminId);
                await _userApprovalHandler.ExecuteApprovedDeleteAsync(
                    request.EntityId!.Value,
                    request,
                    approvedByAdminId,
                    cancellationToken);
                _logger.LogInformation("✅ [EXECUTE-USER] DELETE action completed for user {UserId}", request.EntityId);
                break;

            default:
                _logger.LogWarning("❌ [EXECUTE-USER] Unsupported user action: {Action}", request.Action);
                throw new InvalidOperationException($"Unsupported user action: {request.Action}");
        }
    }

}
