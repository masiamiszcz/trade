using TradingPlatform.Core.Enums;

namespace TradingPlatform.Data.Entities;

public sealed class AdminAuditLogEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AdminId { get; set; }
    public string Action { get; set; } = string.Empty;
    public AuditOutcome Outcome { get; set; }
    public string? TargetType { get; set; }
    public Guid? TargetId { get; set; }
    public Guid? RequestId { get; set; }
    public string? ErrorCode { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? Details { get; set; }
}
