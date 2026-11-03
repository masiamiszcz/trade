using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Interfaces;

public interface ICfdInstrumentSpecificationRepository
{
    Task<CfdInstrumentSpecification?> GetByInstrumentIdAsync(
        Guid instrumentId,
        CancellationToken cancellationToken = default);

    Task AddAsync(
        CfdInstrumentSpecification specification,
        CancellationToken cancellationToken = default);

    Task UpdateAsync(
        CfdInstrumentSpecification specification,
        CancellationToken cancellationToken = default);
}
