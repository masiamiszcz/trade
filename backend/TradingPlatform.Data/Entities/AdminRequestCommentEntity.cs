using TradingPlatform.Core.Enums;

namespace TradingPlatform.Data.Entities;

public sealed class AdminRequestCommentEntity
{
    public Guid Id { get; set; }
    public Guid AdminRequestId { get; set; }
    public Guid AuthorAdminId { get; set; }
    public string Text { get; set; } = string.Empty;
    public AdminRequestCommentKind Kind { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public AdminRequestEntity Request { get; set; } = null!;
    public UserEntity AuthorAdmin { get; set; } = null!;
}
