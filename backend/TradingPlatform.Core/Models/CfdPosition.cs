using TradingPlatform.Core.Enums;

namespace TradingPlatform.Core.Models;

public sealed record CfdPosition(
    Guid Id,
    Guid UserId,
    Guid AccountId,
    Guid InstrumentId,
    string Symbol,
    CfdPositionDirection Direction,
    CfdPositionStatus Status,
    decimal Quantity,
    decimal ContractSize,
    decimal Leverage,
    decimal EntryPrice,
    decimal NotionalValue,
    decimal InitialMargin,
    decimal ReservedMargin,
    string QuoteCurrency,
    string AccountCurrency,
    decimal QuoteToAccountRateAtOpen,
    DateTimeOffset OpenedAtUtc,
    DateTimeOffset? ClosedAtUtc,
    decimal? ClosePrice,
    decimal? RealizedPnl);
