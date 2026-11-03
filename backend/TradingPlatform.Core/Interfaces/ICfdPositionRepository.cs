using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Interfaces;

public interface ICfdPositionRepository
{
    Task<CfdPosition?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<IEnumerable<CfdPosition>> GetByAccountAsync(
        Guid accountId,
        CfdPositionStatus? status = null,
        CancellationToken cancellationToken = default);

    Task AddAsync(CfdPosition position, CancellationToken cancellationToken = default);

    Task UpdateAsync(CfdPosition position, CancellationToken cancellationToken = default);
}
