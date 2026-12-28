
namespace TradingPlatform.Core.Models;

/// <summary>
/// Domain model representing an immutable user audit log entry.
/// Each entry is created once and never modified (append-only log).
/// </summary>
public sealed record AuditLog(
    Guid Id,
    Guid UserId,
    string Action,
    TradingPlatform.Core.Enums.AuditOutcome Outcome,
    string? EntityType,
    Guid? EntityId,
    Guid ProcessId,
    string? ErrorCode,
    string Details,
    string? IpAddress,
    string? UserAgent,
    DateTimeOffset CreatedAtUtc);
