using Microsoft.EntityFrameworkCore;
using System.Data;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Repositories;

public sealed class SqlAccountRepository : IAccountRepository
{
    private readonly TradingPlatformDbContext _dbContext;

    public SqlAccountRepository(TradingPlatformDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<Account?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.Accounts.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        return entity is null ? null : MapToDomain(entity);
    }

    public async Task<Account?> GetMainAccountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.Accounts.FirstOrDefaultAsync(
            x => x.UserId == userId && x.AccountType == AccountType.Main,
            cancellationToken);
        return entity is null ? null : MapToDomain(entity);
    }

    public async Task<IEnumerable<Account>> GetAccountsByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var entities = await _dbContext.Accounts
            .Where(x => x.UserId == userId)
            .ToListAsync(cancellationToken);
        return entities.Select(MapToDomain);
    }

    public async Task AddAsync(Account account, CancellationToken cancellationToken = default)
    {
        var entity = new AccountEntity
        {
            Id = account.Id,
            UserId = account.UserId,
            ParentAccountId = account.ParentAccountId,
            AccountNumber = account.AccountNumber,
            Name = account.Name,
            AccountType = account.AccountType,
            Pillar = account.Pillar,
            Status = account.Status,
            Currency = account.Currency,
            AvailableBalance = account.AvailableBalance,
            ReservedBalance = account.ReservedBalance,
            CreatedAtUtc = account.CreatedAtUtc
        };

        _dbContext.Accounts.Add(entity);
        if (account.AvailableBalance > 0m)
        {
            _dbContext.AccountActivities.Add(new AccountActivityEntity
            {
                Id = Guid.NewGuid(),
                UserId = account.UserId,
                AccountId = account.Id,
                ActivityType = "OpeningBalance",
                Description = "Saldo początkowe konta",
                Amount = account.AvailableBalance,
                Currency = account.Currency,
                BalanceAfter = account.AvailableBalance,
                ReferenceType = "Account",
                ReferenceId = account.Id,
                CreatedAtUtc = account.CreatedAtUtc
            });
        }
        await Task.CompletedTask;
    }

    public async Task<bool> TryAddSubaccountAsync(
        Account account,
        int maximumSubaccounts,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await _dbContext.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var subaccountCount = await _dbContext.Accounts.CountAsync(
            x => x.UserId == account.UserId && x.AccountType == AccountType.Subaccount,
            cancellationToken);
        if (subaccountCount >= maximumSubaccounts)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        _dbContext.Accounts.Add(new AccountEntity
        {
            Id = account.Id,
            UserId = account.UserId,
            ParentAccountId = account.ParentAccountId,
            AccountNumber = account.AccountNumber,
            Name = account.Name,
            AccountType = account.AccountType,
            Pillar = account.Pillar,
            Status = account.Status,
            Currency = account.Currency,
            AvailableBalance = account.AvailableBalance,
            ReservedBalance = account.ReservedBalance,
            CreatedAtUtc = account.CreatedAtUtc
        });

        await _dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task UpdateAsync(Account account, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.Accounts.FirstOrDefaultAsync(x => x.Id == account.Id, cancellationToken);
        
        if (entity is null)
            throw new InvalidOperationException($"Account {account.Id} not found");

        // Update balance fields (RowVersion will be checked automatically on SaveChanges)
        entity.AvailableBalance = account.AvailableBalance;
        entity.ReservedBalance = account.ReservedBalance;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;

        _dbContext.Accounts.Update(entity);
        await Task.CompletedTask;
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => _dbContext.SaveChangesAsync(cancellationToken);

    private static Account MapToDomain(AccountEntity entity)
        => new Account(
            entity.Id,
            entity.UserId,
            entity.ParentAccountId,
            entity.AccountNumber,
            entity.Name,
            entity.AccountType,
            entity.Pillar,
            entity.Status,
            entity.Currency,
            entity.AvailableBalance,
            entity.ReservedBalance,
            entity.CreatedAtUtc);
}
