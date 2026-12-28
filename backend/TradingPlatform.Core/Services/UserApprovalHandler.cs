using Microsoft.Extensions.Logging;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Services;

/// <summary>
/// Handler for executing approved user management actions
/// Handles deletion, blocking, unblocking, and other admin operations on users
/// </summary>
public sealed class UserApprovalHandler : IUserApprovalHandler
{
    private readonly IUserRepository _userRepository;
    private readonly IAuditService _auditService;
    private readonly ILogger<UserApprovalHandler> _logger;

    public UserApprovalHandler(
        IUserRepository userRepository,
        IAuditService auditService,
        ILogger<UserApprovalHandler> logger)
    {
        _userRepository = userRepository;
        _auditService = auditService;
        _logger = logger;
    }

    /// <summary>
    /// Execute approved user deletion (soft delete)
    /// Sets user Status to Deleted and DeletedAtUtc timestamp
    /// </summary>
    public async Task ExecuteApprovedDeleteAsync(
        Guid userId,
        AdminRequest request,
        Guid approvedByAdminId,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation(
            "Executing approved deletion for user {UserId} (approved by admin {ApprovedByAdminId})",
            userId,
            approvedByAdminId);

        // Get the user
        var user = await _userRepository.GetByIdAsync(userId, cancellationToken)
            ?? throw new InvalidOperationException($"User with ID {userId} not found");

        // Perform soft delete
        var deletedUser = user with
        {
            Status = UserStatus.Deleted,
            DeletedAtUtc = DateTimeOffset.UtcNow
        };

        // Update the user in database
        await _userRepository.UpdateAsync(deletedUser, cancellationToken);

        _logger.LogInformation(
            "✅ User {UserId} successfully deleted (status set to Deleted)",
            userId);

        // Log the deletion with full audit trail
        await _auditService.LogAdminActionAsync(
            new AdminAuditEvent(
                approvedByAdminId,
                AdminAuditAction.UserDeleted,
                AuditOutcome.Succeeded,
                TargetType: "User",
                TargetId: userId,
                RequestId: request.Id,
                Details: new
                {
                    reason = request.Reason,
                    requestedBy = request.RequestedByAdminId
                }),
            cancellationToken);

        _logger.LogInformation(
            "Audit log created for user deletion: {UserId} by admin {ApprovedByAdminId}",
            userId,
            approvedByAdminId);
    }
}
