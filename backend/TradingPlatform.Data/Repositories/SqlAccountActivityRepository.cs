using Microsoft.EntityFrameworkCore;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Repositories;

public sealed class SqlAccountActivityRepository : IAccountActivityRepository
{
    private readonly TradingPlatformDbContext _dbContext;

    public SqlAccountActivityRepository(TradingPlatformDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IReadOnlyList<AccountActivity>> GetByUserIdAsync(
        Guid userId,
        Guid? accountId,
        int limit,
        int offset,
        CancellationToken cancellationToken = default)
    {
        IQueryable<AccountActivityEntity> query = _dbContext.AccountActivities
            .AsNoTracking()
            .Include(x => x.Account)
            .Where(x => x.UserId == userId);

        if (accountId.HasValue)
            query = query.Where(x => x.AccountId == accountId.Value);

        var entities = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .ThenByDescending(x => x.Id)
            .Skip(offset)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return entities.Select(MapToModel).ToArray();
    }

    public Task<int> GetCountByUserIdAsync(
        Guid userId,
        Guid? accountId,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.AccountActivities.Where(x => x.UserId == userId);
        if (accountId.HasValue)
            query = query.Where(x => x.AccountId == accountId.Value);
        return query.CountAsync(cancellationToken);
    }

    public Task AddAsync(AccountActivity activity, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _dbContext.AccountActivities.Add(new AccountActivityEntity
        {
            Id = activity.Id,
            UserId = activity.UserId,
            AccountId = activity.AccountId,
            ActivityType = activity.ActivityType,
            InstrumentSymbol = activity.InstrumentSymbol,
            Description = activity.Description,
            Amount = activity.Amount,
            Currency = activity.Currency,
            BalanceAfter = activity.BalanceAfter,
            ReferenceType = activity.ReferenceType,
            ReferenceId = activity.ReferenceId,
            CreatedAtUtc = activity.CreatedAtUtc
        });
        return Task.CompletedTask;
    }

    private static AccountActivity MapToModel(AccountActivityEntity entity) =>
        new(
            entity.Id,
            entity.UserId,
            entity.AccountId,
            entity.Account.AccountNumber,
            entity.Account.Name,
            entity.ActivityType,
            entity.InstrumentSymbol,
            entity.Description,
            entity.Amount,
            entity.Currency,
            entity.BalanceAfter,
            entity.ReferenceType,
            entity.ReferenceId,
            entity.CreatedAtUtc);
}
