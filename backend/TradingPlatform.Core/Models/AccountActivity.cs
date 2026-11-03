namespace TradingPlatform.Core.Models;

public sealed record AccountActivity(
    Guid Id,
    Guid UserId,
    Guid AccountId,
    string AccountNumber,
    string AccountName,
    string ActivityType,
    string? InstrumentSymbol,
    string Description,
    decimal Amount,
    string Currency,
    decimal BalanceAfter,
    string ReferenceType,
    Guid ReferenceId,
    DateTimeOffset CreatedAtUtc);
