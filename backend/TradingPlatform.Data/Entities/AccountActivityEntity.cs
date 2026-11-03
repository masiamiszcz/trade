namespace TradingPlatform.Data.Entities;

public sealed class AccountActivityEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid AccountId { get; set; }
    public string ActivityType { get; set; } = string.Empty;
    public string? InstrumentSymbol { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public decimal BalanceAfter { get; set; }
    public string ReferenceType { get; set; } = string.Empty;
    public Guid ReferenceId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public AccountEntity Account { get; set; } = null!;
    public UserEntity User { get; set; } = null!;
}
