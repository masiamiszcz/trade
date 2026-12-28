using Microsoft.EntityFrameworkCore;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Repositories;

public sealed class SqlAdminAuditLogRepository : IAdminAuditLogRepository
{
    private readonly TradingPlatformDbContext _dbContext;

    public SqlAdminAuditLogRepository(TradingPlatformDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IEnumerable<AdminAuditLog>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var entities = await _dbContext.AdminAuditLogs
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);

        return entities.Select(MapToDomain);
    }

    public async Task<IEnumerable<AdminAuditLog>> GetByAdminIdAsync(
        Guid adminId,
        CancellationToken cancellationToken = default)
    {
        var entities = await _dbContext.AdminAuditLogs
            .AsNoTracking()
            .Where(x => x.AdminId == adminId)
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);

        return entities.Select(MapToDomain);
    }

    public async Task<IEnumerable<AdminAuditLog>> GetRecentAsync(
        int count = 50,
        CancellationToken cancellationToken = default)
    {
        var entities = await _dbContext.AdminAuditLogs
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAt)
            .Take(count)
            .ToListAsync(cancellationToken);

        return entities.Select(MapToDomain);
    }

    public async Task AddAsync(AdminAuditLog log, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(log);

        await _dbContext.AdminAuditLogs.AddAsync(new AdminAuditLogEntity
        {
            Id = log.Id,
            AdminId = log.AdminId,
            Action = log.Action,
            Outcome = log.Outcome,
            TargetType = log.TargetType,
            TargetId = log.TargetId,
            RequestId = log.RequestId,
            ErrorCode = log.ErrorCode,
            IpAddress = log.IpAddress,
            UserAgent = log.UserAgent,
            CreatedAt = log.CreatedAtUtc,
            Details = log.Details
        }, cancellationToken);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => _dbContext.SaveChangesAsync(cancellationToken);

    public async Task<(IEnumerable<AdminAuditLog> Items, int TotalCount)> GetPagedAsync(
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (pageNumber < 1)
            throw new ArgumentOutOfRangeException(nameof(pageNumber));
        if (pageSize < 1)
            throw new ArgumentOutOfRangeException(nameof(pageSize));

        var query = _dbContext.AdminAuditLogs.AsNoTracking();
        var totalCount = await query.CountAsync(cancellationToken);
        var entities = await query
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (entities.Select(MapToDomain), totalCount);
    }

    private static AdminAuditLog MapToDomain(AdminAuditLogEntity entity)
        => new(
            entity.Id,
            entity.AdminId,
            entity.Action,
            entity.Outcome,
            entity.TargetType,
            entity.TargetId,
            entity.RequestId,
            entity.ErrorCode,
            entity.IpAddress,
            entity.UserAgent,
            entity.CreatedAt,
            entity.Details);
}
