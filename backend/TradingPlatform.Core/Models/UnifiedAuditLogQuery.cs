using TradingPlatform.Core.Enums;

namespace TradingPlatform.Core.Models;

public sealed record UnifiedAuditLogQuery(
    int Page,
    int PageSize,
    string? Search = null,
    string? Category = null,
    AuditOutcome? Outcome = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    string SortBy = "createdAtUtc",
    bool SortDescending = true);
