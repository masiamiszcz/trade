using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Interfaces;

public interface IAccountTransferRepository
{
    Task AddAsync(AccountTransfer transfer, CancellationToken cancellationToken = default);
}
