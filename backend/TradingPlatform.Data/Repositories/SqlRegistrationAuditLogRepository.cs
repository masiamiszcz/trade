using Microsoft.EntityFrameworkCore;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Repositories;

public sealed class SqlRegistrationAuditLogRepository : IRegistrationAuditLogRepository
{
    private readonly TradingPlatformDbContext _dbContext;

    public SqlRegistrationAuditLogRepository(TradingPlatformDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task AddAsync(RegistrationAuditLog log, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(log);

        await _dbContext.RegistrationLogs.AddAsync(new RegistrationLogEntity
        {
            Id = log.Id,
            UserId = log.UserId,
            ProcessId = log.ProcessId,
            SubjectIdentifierHash = log.SubjectIdentifierHash,
            Action = log.Action,
            Outcome = log.Outcome,
            IpAddress = log.IpAddress,
            UserAgent = log.UserAgent,
            ErrorCode = log.ErrorCode,
            CreatedAt = log.CreatedAtUtc,
            Details = log.Details
        }, cancellationToken);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => _dbContext.SaveChangesAsync(cancellationToken);

    public async Task<(IEnumerable<RegistrationAuditLog> Items, int TotalCount)> GetPagedAsync(
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1)
            throw new ArgumentOutOfRangeException(nameof(pageNumber));
        if (pageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(pageSize));

        var query = _dbContext.RegistrationLogs.AsNoTracking();
        var totalCount = await query.CountAsync(cancellationToken);
        var entities = await query
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (entities.Select(MapToDomain), totalCount);
    }

    private static RegistrationAuditLog MapToDomain(RegistrationLogEntity entity)
        => new(
            entity.Id,
            entity.UserId,
            entity.ProcessId,
            entity.Action,
            entity.Outcome,
            entity.SubjectIdentifierHash,
            entity.IpAddress,
            entity.UserAgent,
            entity.ErrorCode,
            entity.CreatedAt,
            entity.Details);
}
