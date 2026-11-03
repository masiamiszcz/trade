using Microsoft.EntityFrameworkCore;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Repositories;

public sealed class SqlCfdPositionRepository : ICfdPositionRepository
{
    private readonly TradingPlatformDbContext _dbContext;

    public SqlCfdPositionRepository(TradingPlatformDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<CfdPosition?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.CfdPositions
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        return entity is null ? null : MapToModel(entity);
    }

    public async Task<IEnumerable<CfdPosition>> GetByAccountAsync(
        Guid accountId,
        CfdPositionStatus? status = null,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.CfdPositions
            .AsNoTracking()
            .Where(x => x.AccountId == accountId);

        if (status.HasValue)
            query = query.Where(x => x.Status == status.Value);

        var entities = await query
            .OrderByDescending(x => x.OpenedAtUtc)
            .ToListAsync(cancellationToken);

        return entities.Select(MapToModel);
    }

    public Task AddAsync(CfdPosition position, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _dbContext.CfdPositions.Add(new CfdPositionEntity
        {
            Id = position.Id,
            UserId = position.UserId,
            AccountId = position.AccountId,
            InstrumentId = position.InstrumentId,
            Symbol = position.Symbol,
            Direction = position.Direction,
            Status = position.Status,
            Quantity = position.Quantity,
            ContractSize = position.ContractSize,
            Leverage = position.Leverage,
            EntryPrice = position.EntryPrice,
            NotionalValue = position.NotionalValue,
            InitialMargin = position.InitialMargin,
            ReservedMargin = position.ReservedMargin,
            QuoteCurrency = position.QuoteCurrency,
            AccountCurrency = position.AccountCurrency,
            QuoteToAccountRateAtOpen = position.QuoteToAccountRateAtOpen,
            OpenedAtUtc = position.OpenedAtUtc,
            ClosedAtUtc = position.ClosedAtUtc,
            ClosePrice = position.ClosePrice,
            RealizedPnl = position.RealizedPnl
        });

        return Task.CompletedTask;
    }

    public async Task UpdateAsync(CfdPosition position, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.CfdPositions
            .FirstOrDefaultAsync(x => x.Id == position.Id, cancellationToken);

        if (entity is null)
            throw new InvalidOperationException($"CFD position {position.Id} was not found");

        entity.Status = position.Status;
        entity.ReservedMargin = position.ReservedMargin;
        entity.ClosedAtUtc = position.ClosedAtUtc;
        entity.ClosePrice = position.ClosePrice;
        entity.RealizedPnl = position.RealizedPnl;
    }

    private static CfdPosition MapToModel(CfdPositionEntity entity) =>
        new(
            entity.Id,
            entity.UserId,
            entity.AccountId,
            entity.InstrumentId,
            entity.Symbol,
            entity.Direction,
            entity.Status,
            entity.Quantity,
            entity.ContractSize,
            entity.Leverage,
            entity.EntryPrice,
            entity.NotionalValue,
            entity.InitialMargin,
            entity.ReservedMargin,
            entity.QuoteCurrency,
            entity.AccountCurrency,
            entity.QuoteToAccountRateAtOpen,
            entity.OpenedAtUtc,
            entity.ClosedAtUtc,
            entity.ClosePrice,
            entity.RealizedPnl);
}
