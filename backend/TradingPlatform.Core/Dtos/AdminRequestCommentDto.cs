namespace TradingPlatform.Core.Dtos;

public sealed record AdminRequestCommentDto(
    Guid Id,
    Guid AdminRequestId,
    Guid AuthorAdminId,
    string AuthorUserName,
    string AuthorDisplayName,
    string Text,
    string Kind,
    DateTimeOffset CreatedAtUtc);
