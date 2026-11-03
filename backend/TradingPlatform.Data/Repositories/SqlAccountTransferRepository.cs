using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Repositories;

public sealed class SqlAccountTransferRepository : IAccountTransferRepository
{
    private readonly TradingPlatformDbContext _dbContext;

    public SqlAccountTransferRepository(TradingPlatformDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task AddAsync(AccountTransfer transfer, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _dbContext.AccountTransfers.Add(new AccountTransferEntity
        {
            Id = transfer.Id,
            FromAccountId = transfer.FromAccountId,
            ToAccountId = transfer.ToAccountId,
            Amount = transfer.Amount,
            Currency = transfer.Currency,
            DestinationAmount = transfer.DestinationAmount,
            DestinationCurrency = transfer.DestinationCurrency,
            ExchangeRate = transfer.ExchangeRate,
            TransferType = transfer.TransferType,
            Status = transfer.Status,
            Title = transfer.Title,
            CreatedAtUtc = transfer.CreatedAtUtc,
            CompletedAtUtc = transfer.CompletedAtUtc
        });
        return Task.CompletedTask;
    }
}
