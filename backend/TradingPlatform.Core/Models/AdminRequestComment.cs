using TradingPlatform.Core.Enums;

namespace TradingPlatform.Core.Models;

public sealed record AdminRequestComment(
    Guid Id,
    Guid AdminRequestId,
    Guid AuthorAdminId,
    string Text,
    AdminRequestCommentKind Kind,
    DateTimeOffset CreatedAtUtc,
    string? AuthorUserName = null,
    string? AuthorDisplayName = null);
