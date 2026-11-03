using TradingPlatform.Core.Enums;

namespace TradingPlatform.Core.Models;

public sealed record AccountTransfer(
    Guid Id,
    Guid? FromAccountId,
    Guid? ToAccountId,
    decimal Amount,
    string Currency,
    decimal? DestinationAmount,
    string? DestinationCurrency,
    decimal? ExchangeRate,
    TransferType TransferType,
    TransferStatus Status,
    string? Title,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? CompletedAtUtc);
