using TradingPlatform.Core.Enums;

namespace TradingPlatform.Core.Models;

public sealed record UnifiedAuditLog(
    Guid Id,
    string Category,
    string Action,
    Guid? ActorId,
    string? ActorName,
    string ActorRole,
    AuditOutcome Outcome,
    string? TargetType,
    Guid? TargetId,
    Guid? ProcessId,
    Guid? RequestId,
    string? ErrorCode,
    DateTimeOffset CreatedAtUtc,
    string? IpAddress,
    string? UserAgent,
    string? Details);
