namespace TradingPlatform.Data.Entities;

public sealed class CfdInstrumentSpecificationEntity
{
    public Guid InstrumentId { get; set; }
    public decimal ContractSize { get; set; }
    public decimal MinimumLeverage { get; set; }
    public decimal MaximumLeverage { get; set; }
    public bool IsTradingEnabled { get; set; }

    public InstrumentEntity Instrument { get; set; } = null!;
}
