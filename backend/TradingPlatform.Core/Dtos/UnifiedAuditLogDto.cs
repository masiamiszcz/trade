namespace TradingPlatform.Core.Dtos;

public sealed record UnifiedAuditLogDto(
    Guid Id,
    string Category,
    string Action,
    Guid? ActorId,
    string? ActorName,
    string ActorRole,
    string Outcome,
    string? TargetType,
    Guid? TargetId,
    Guid? ProcessId,
    Guid? RequestId,
    string? ErrorCode,
    DateTimeOffset CreatedAtUtc,
    string? IpAddress,
    string? UserAgent,
    string? Details);

public sealed record UnifiedAuditLogsPageDto(
    IReadOnlyList<UnifiedAuditLogDto> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages);
