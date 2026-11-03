using TradingPlatform.Core.Enums;

namespace TradingPlatform.Core.Models;

public sealed record CfdTransaction(
    Guid Id,
    Guid PositionId,
    Guid UserId,
    Guid AccountId,
    Guid InstrumentId,
    string Symbol,
    CfdTransactionType Type,
    CfdPositionDirection Direction,
    decimal Quantity,
    decimal ExecutionPrice,
    decimal Leverage,
    decimal NotionalValue,
    decimal MarginAmount,
    decimal RealizedPnl,
    string QuoteCurrency,
    string Currency,
    decimal QuoteToAccountRate,
    DateTimeOffset CreatedAtUtc);
