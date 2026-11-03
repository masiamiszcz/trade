using TradingPlatform.Core.Enums;

namespace TradingPlatform.Data.Entities;

public sealed class CfdPositionEntity
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid AccountId { get; set; }
    public Guid InstrumentId { get; set; }
    public string Symbol { get; set; } = string.Empty;
    public CfdPositionDirection Direction { get; set; }
    public CfdPositionStatus Status { get; set; }
    public decimal Quantity { get; set; }
    public decimal ContractSize { get; set; }
    public decimal Leverage { get; set; }
    public decimal EntryPrice { get; set; }
    public decimal NotionalValue { get; set; }
    public decimal InitialMargin { get; set; }
    public decimal ReservedMargin { get; set; }
    public string QuoteCurrency { get; set; } = string.Empty;
    public string AccountCurrency { get; set; } = string.Empty;
    public decimal QuoteToAccountRateAtOpen { get; set; }
    public DateTimeOffset OpenedAtUtc { get; set; }
    public DateTimeOffset? ClosedAtUtc { get; set; }
    public decimal? ClosePrice { get; set; }
    public decimal? RealizedPnl { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public AccountEntity Account { get; set; } = null!;
    public InstrumentEntity Instrument { get; set; } = null!;
    public UserEntity User { get; set; } = null!;
    public ICollection<CfdTransactionEntity> Transactions { get; set; } = [];
}
