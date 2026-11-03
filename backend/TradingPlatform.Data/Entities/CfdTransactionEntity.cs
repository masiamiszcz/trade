using TradingPlatform.Core.Enums;

namespace TradingPlatform.Data.Entities;

public sealed class CfdTransactionEntity
{
    public Guid Id { get; set; }
    public Guid PositionId { get; set; }
    public Guid UserId { get; set; }
    public Guid AccountId { get; set; }
    public Guid InstrumentId { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public CfdTransactionType Type { get; set; }
    public CfdPositionDirection Direction { get; set; }
    public decimal Quantity { get; set; }
    public decimal ExecutionPrice { get; set; }
    public decimal Leverage { get; set; }
    public decimal NotionalValue { get; set; }
    public decimal MarginAmount { get; set; }
    public decimal RealizedPnl { get; set; }
    public string QuoteCurrency { get; set; } = string.Empty;
    public string Currency { get; set; } = string.Empty;
    public decimal QuoteToAccountRate { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }

    public CfdPositionEntity Position { get; set; } = null!;
    public AccountEntity Account { get; set; } = null!;
    public InstrumentEntity Instrument { get; set; } = null!;
    public UserEntity User { get; set; } = null!;
}
