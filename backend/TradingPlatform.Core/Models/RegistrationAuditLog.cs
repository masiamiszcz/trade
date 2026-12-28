using TradingPlatform.Core.Enums;

namespace TradingPlatform.Core.Models;

public sealed record RegistrationAuditLog(
    Guid Id,
    Guid? UserId,
    Guid ProcessId,
    string Action,
    AuditOutcome Outcome,
    string? SubjectIdentifierHash,
    string? IpAddress,
    string? UserAgent,
    string? ErrorCode,
    DateTimeOffset CreatedAtUtc,
    string? Details);
