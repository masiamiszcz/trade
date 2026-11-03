namespace TradingPlatform.Core.Models;

public sealed record CfdInstrumentSpecification(
    Guid InstrumentId,
    decimal ContractSize,
    decimal MinimumLeverage,
    decimal MaximumLeverage,
    bool IsTradingEnabled);
