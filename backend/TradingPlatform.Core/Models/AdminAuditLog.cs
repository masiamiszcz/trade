using TradingPlatform.Core.Enums;

namespace TradingPlatform.Core.Models;

public sealed record AdminAuditLog(
    Guid Id,
    Guid AdminId,
    string Action,
    AuditOutcome Outcome,
    string? TargetType,
    Guid? TargetId,
    Guid? RequestId,
    string? ErrorCode,
    string? IpAddress,
    string? UserAgent,
    DateTimeOffset CreatedAtUtc,
    string? Details);
