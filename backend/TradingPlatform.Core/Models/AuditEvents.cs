using TradingPlatform.Core.Enums;

namespace TradingPlatform.Core.Models;

public sealed record RegistrationAuditEvent(
    Guid? UserId,
    Guid? ProcessId,
    RegistrationAuditAction Action,
    AuditOutcome Outcome,
    string? SubjectIdentifier = null,
    string? IpAddress = null,
    string? UserAgent = null,
    string? ErrorCode = null,
    object? Details = null);

public sealed record AdminAuditEvent(
    Guid AdminId,
    AdminAuditAction Action,
    AuditOutcome Outcome,
    string? TargetType = null,
    Guid? TargetId = null,
    Guid? RequestId = null,
    string? ErrorCode = null,
    string? IpAddress = null,
    string? UserAgent = null,
    object? Details = null);

public sealed record UserAuditEvent(
    Guid UserId,
    string Action,
    AuditOutcome Outcome,
    string? EntityType = null,
    Guid? EntityId = null,
    Guid? ProcessId = null,
    string? ErrorCode = null,
    string? IpAddress = null,
    string? UserAgent = null,
    object? Details = null);
