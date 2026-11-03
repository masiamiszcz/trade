using TradingPlatform.Core.Enums;
using System.Text.Json.Serialization;

namespace TradingPlatform.Core.Dtos;

public sealed record AccountActivityDto(
    Guid Id,
    Guid AccountId,
    string AccountNumber,
    string AccountName,
    string ActivityType,
    string? InstrumentSymbol,
    string Description,
    decimal Amount,
    string Currency,
    decimal BalanceAfter,
    DateTimeOffset CreatedAtUtc,
    string Status);

public sealed record CreateSubaccountRequestDto(
    string Name,
    [property: JsonConverter(typeof(JsonStringEnumConverter))]
    AccountPillar Pillar,
    string Currency);

public sealed record MoneyOperationRequestDto(
    decimal Amount,
    string? Description);

public sealed record AccountTransferQuoteRequestDto(
    Guid FromAccountId,
    Guid ToAccountId,
    decimal Amount);

public sealed record AccountTransferQuoteDto(
    Guid FromAccountId,
    string FromAccountNumber,
    string FromCurrency,
    Guid ToAccountId,
    string ToAccountNumber,
    string ToCurrency,
    decimal SourceAmount,
    decimal DestinationAmount,
    decimal ExchangeRate,
    DateTimeOffset ExpiresAtUtc);

public sealed record AccountTransferRequestDto(
    Guid FromAccountId,
    Guid ToAccountId,
    decimal Amount,
    decimal QuotedDestinationAmount,
    decimal QuotedExchangeRate,
    DateTimeOffset QuoteExpiresAtUtc,
    string? Description);

public sealed record AccountTransferResultDto(
    Guid TransferId,
    Guid FromAccountId,
    Guid ToAccountId,
    decimal SourceAmount,
    string SourceCurrency,
    decimal DestinationAmount,
    string DestinationCurrency,
    decimal ExchangeRate,
    DateTimeOffset CompletedAtUtc);
