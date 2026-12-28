using TradingPlatform.Core.Enums;

namespace TradingPlatform.Data.Entities;

public sealed class RegistrationLogEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? UserId { get; set; }
    public Guid ProcessId { get; set; }
    public string? SubjectIdentifierHash { get; set; }
    public string Action { get; set; } = string.Empty;
    public AuditOutcome Outcome { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public string? ErrorCode { get; set; }
    public string? LegacyErrorMessage { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? Details { get; set; }
}
