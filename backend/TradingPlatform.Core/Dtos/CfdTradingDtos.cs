using TradingPlatform.Core.Enums;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace TradingPlatform.Core.Dtos;

/// <summary>Request to open a CFD position using the authenticated user's main account.</summary>
public sealed record OpenCfdPositionRequestDto
{
    [Required, StringLength(30, MinimumLength = 1)]
    public required string Symbol { get; init; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public required CfdPositionDirection Direction { get; init; }

    [Range(typeof(decimal), "0.00000001", "999999999999.99999999")]
    public decimal Quantity { get; init; }

    [Range(typeof(decimal), "1", "1000")]
    public decimal Leverage { get; init; }

    [Range(typeof(decimal), "0.00000001", "999999999999.99999999")]
    public decimal RequestedPrice { get; init; }
}

/// <summary>Request to close an open CFD position at the current market price.</summary>
public sealed record CloseCfdPositionRequestDto
{
    [Range(typeof(decimal), "0.00000001", "999999999999.99999999")]
    public decimal RequestedPrice { get; init; }
}

/// <summary>Position details returned by the CFD trading API.</summary>
public sealed record CfdPositionDto(
    Guid Id,
    string Symbol,
    [property: JsonConverter(typeof(JsonStringEnumConverter))]
    CfdPositionDirection Direction,
    string Status,
    decimal Quantity,
    decimal ContractSize,
    decimal Leverage,
    decimal EntryPrice,
    decimal? ClosePrice,
    decimal NotionalValue,
    decimal ReservedMargin,
    decimal? RealizedPnl,
    string QuoteCurrency,
    string Currency,
    DateTimeOffset OpenedAtUtc,
    DateTimeOffset? ClosedAtUtc);

/// <summary>Execution details for an opened or closed CFD position.</summary>
public sealed record CfdTransactionDto(
    Guid Id,
    Guid PositionId,
    string Symbol,
    [property: JsonConverter(typeof(JsonStringEnumConverter))]
    CfdTransactionType Type,
    [property: JsonConverter(typeof(JsonStringEnumConverter))]
    CfdPositionDirection Direction,
    decimal Quantity,
    decimal ExecutionPrice,
    decimal Leverage,
    decimal NotionalValue,
    decimal MarginAmount,
    decimal RealizedPnl,
    string QuoteCurrency,
    string Currency,
    DateTimeOffset CreatedAtUtc);

/// <summary>Trading parameters and account-currency conversion for a CFD instrument.</summary>
public sealed record CfdTradingSpecificationDto(
    string Symbol,
    string QuoteCurrency,
    string AccountCurrency,
    decimal ContractSize,
    decimal MinimumLeverage,
    decimal MaximumLeverage,
    decimal QuoteToAccountRate);
