using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Interfaces;

public interface IAccountActivityRepository
{
    Task<IReadOnlyList<AccountActivity>> GetByUserIdAsync(
        Guid userId,
        Guid? accountId,
        int limit,
        int offset,
        CancellationToken cancellationToken = default);

    Task<int> GetCountByUserIdAsync(
        Guid userId,
        Guid? accountId,
        CancellationToken cancellationToken = default);

    Task AddAsync(AccountActivity activity, CancellationToken cancellationToken = default);
}
