using Microsoft.EntityFrameworkCore;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Repositories;

public sealed class SqlCfdTransactionRepository : ICfdTransactionRepository
{
    private readonly TradingPlatformDbContext _dbContext;

    public SqlCfdTransactionRepository(TradingPlatformDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IEnumerable<CfdTransaction>> GetByAccountAsync(
        Guid accountId,
        int limit = 50,
        int offset = 0,
        CancellationToken cancellationToken = default)
    {
        var entities = await _dbContext.CfdTransactions
            .AsNoTracking()
            .Where(x => x.AccountId == accountId)
            .OrderByDescending(x => x.CreatedAtUtc)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return entities.Select(MapToModel);
    }

    public Task<int> GetCountByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default) =>
        _dbContext.CfdTransactions
            .CountAsync(x => x.AccountId == accountId, cancellationToken);

    public Task AddAsync(CfdTransaction transaction, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _dbContext.CfdTransactions.Add(new CfdTransactionEntity
        {
            Id = transaction.Id,
            PositionId = transaction.PositionId,
            UserId = transaction.UserId,
            AccountId = transaction.AccountId,
            InstrumentId = transaction.InstrumentId,
            Symbol = transaction.Symbol,
            Type = transaction.Type,
            Direction = transaction.Direction,
            Quantity = transaction.Quantity,
            ExecutionPrice = transaction.ExecutionPrice,
            Leverage = transaction.Leverage,
            NotionalValue = transaction.NotionalValue,
            MarginAmount = transaction.MarginAmount,
            RealizedPnl = transaction.RealizedPnl,
            QuoteCurrency = transaction.QuoteCurrency,
            Currency = transaction.Currency,
            QuoteToAccountRate = transaction.QuoteToAccountRate,
            CreatedAtUtc = transaction.CreatedAtUtc
        });

        return Task.CompletedTask;
    }

    private static CfdTransaction MapToModel(CfdTransactionEntity entity) =>
        new(
            entity.Id,
            entity.PositionId,
            entity.UserId,
            entity.AccountId,
            entity.InstrumentId,
            entity.Symbol,
            entity.Type,
            entity.Direction,
            entity.Quantity,
            entity.ExecutionPrice,
            entity.Leverage,
            entity.NotionalValue,
            entity.MarginAmount,
            entity.RealizedPnl,
            entity.QuoteCurrency,
            entity.Currency,
            entity.QuoteToAccountRate,
            entity.CreatedAtUtc);
}
