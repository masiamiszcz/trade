using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Interfaces;

public interface ICfdTransactionRepository
{
    Task<int> GetCountByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default);

    Task<IEnumerable<CfdTransaction>> GetByAccountAsync(
        Guid accountId,
        int limit = 50,
        int offset = 0,
        CancellationToken cancellationToken = default);

    Task AddAsync(CfdTransaction transaction, CancellationToken cancellationToken = default);
}
