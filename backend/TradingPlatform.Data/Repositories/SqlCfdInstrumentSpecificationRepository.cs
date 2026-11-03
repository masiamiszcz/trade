using Microsoft.EntityFrameworkCore;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Repositories;

public sealed class SqlCfdInstrumentSpecificationRepository : ICfdInstrumentSpecificationRepository
{
    private readonly TradingPlatformDbContext _dbContext;

    public SqlCfdInstrumentSpecificationRepository(TradingPlatformDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<CfdInstrumentSpecification?> GetByInstrumentIdAsync(
        Guid instrumentId,
        CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.CfdInstrumentSpecifications
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.InstrumentId == instrumentId, cancellationToken);

        return entity is null ? null : MapToModel(entity);
    }

    public Task AddAsync(
        CfdInstrumentSpecification specification,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _dbContext.CfdInstrumentSpecifications.Add(new CfdInstrumentSpecificationEntity
        {
            InstrumentId = specification.InstrumentId,
            ContractSize = specification.ContractSize,
            MinimumLeverage = specification.MinimumLeverage,
            MaximumLeverage = specification.MaximumLeverage,
            IsTradingEnabled = specification.IsTradingEnabled
        });

        return Task.CompletedTask;
    }

    public async Task UpdateAsync(
        CfdInstrumentSpecification specification,
        CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.CfdInstrumentSpecifications
            .FirstOrDefaultAsync(x => x.InstrumentId == specification.InstrumentId, cancellationToken);

        if (entity is null)
            throw new InvalidOperationException(
                $"CFD instrument specification for {specification.InstrumentId} was not found");

        entity.ContractSize = specification.ContractSize;
        entity.MinimumLeverage = specification.MinimumLeverage;
        entity.MaximumLeverage = specification.MaximumLeverage;
        entity.IsTradingEnabled = specification.IsTradingEnabled;
    }

    private static CfdInstrumentSpecification MapToModel(CfdInstrumentSpecificationEntity entity) =>
        new(
            entity.InstrumentId,
            entity.ContractSize,
            entity.MinimumLeverage,
            entity.MaximumLeverage,
            entity.IsTradingEnabled);
}
