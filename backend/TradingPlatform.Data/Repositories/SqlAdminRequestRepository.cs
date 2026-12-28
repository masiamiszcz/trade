
using Microsoft.EntityFrameworkCore;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Repositories;

/// <summary>
/// SQL Server implementation of IAdminRequestRepository
/// Handles persistence of admin requests with two-step approval workflow
/// </summary>
public sealed class SqlAdminRequestRepository : IAdminRequestRepository
{
    private readonly TradingPlatformDbContext _dbContext;

    public SqlAdminRequestRepository(TradingPlatformDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<AdminRequest?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.AdminRequests
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        return entity is null ? null : MapToDomain(entity);
    }

    public async Task<IReadOnlyList<AdminRequestComment>> GetCommentsAsync(
        Guid requestId,
        CancellationToken cancellationToken = default)
    {
        var entities = await _dbContext.AdminRequestComments
            .AsNoTracking()
            .Include(comment => comment.AuthorAdmin)
            .Where(comment => comment.AdminRequestId == requestId)
            .OrderBy(comment => comment.CreatedAtUtc)
            .ThenBy(comment => comment.Id)
            .ToListAsync(cancellationToken);

        return entities.Select(MapToComment).ToArray();
    }

    public async Task AddCommentAsync(
        AdminRequestComment comment,
        CancellationToken cancellationToken = default)
    {
        var entity = new AdminRequestCommentEntity
        {
            Id = comment.Id,
            AdminRequestId = comment.AdminRequestId,
            AuthorAdminId = comment.AuthorAdminId,
            Text = comment.Text,
            Kind = comment.Kind,
            CreatedAtUtc = comment.CreatedAtUtc
        };

        await _dbContext.AdminRequestComments.AddAsync(entity, cancellationToken);
    }

    public async Task<IEnumerable<AdminRequest>> GetPendingAsync(CancellationToken cancellationToken = default)
    {
        var entities = await _dbContext.AdminRequests
            .AsNoTracking()
            .Where(x => x.Status == AdminRequestStatus.Pending)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        return entities.Select(MapToDomain);
    }

    public async Task<IEnumerable<AdminRequest>> GetByEntityAsync(string entityType, Guid? entityId, CancellationToken cancellationToken = default)
    {
        var entities = await _dbContext.AdminRequests
            .AsNoTracking()
            .Where(x => x.EntityType == entityType && x.EntityId == entityId)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        return entities.Select(MapToDomain);
    }

    public async Task<IEnumerable<AdminRequest>> GetByInstrumentIdAsync(Guid instrumentId, CancellationToken cancellationToken = default)
    {
        // Backward compatibility: Instrument requests use EntityType = "Instrument" and EntityId = instrumentId
        return await GetByEntityAsync("Instrument", instrumentId, cancellationToken);
    }

    public async Task<IEnumerable<AdminRequest>> GetByRequestedByAdminIdAsync(Guid adminId, CancellationToken cancellationToken = default)
    {
        var entities = await _dbContext.AdminRequests
            .AsNoTracking()
            .Where(x => x.RequestedByAdminId == adminId)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        return entities.Select(MapToDomain);
    }

    public async Task<(IEnumerable<AdminRequest> Items, int TotalCount)> GetPagedAsync(
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = _dbContext.AdminRequests.AsNoTracking();
        var totalCount = await query.CountAsync(cancellationToken);

        var entities = await query
            .OrderByDescending(x => x.CreatedAtUtc)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (entities.Select(MapToDomain), totalCount);
    }

    public async Task AddAsync(AdminRequest request, CancellationToken cancellationToken = default)
    {
        var entity = new AdminRequestEntity
        {
            Id = request.Id,
            EntityType = request.EntityType,
            EntityId = request.EntityId,
            RequestedByAdminId = request.RequestedByAdminId,
            ApprovedByAdminId = request.ApprovedByAdminId,
            Action = request.Action,
            Reason = request.Reason,
            Status = request.Status,
            CreatedAtUtc = request.CreatedAtUtc,
            ApprovedAtUtc = request.ApprovedAtUtc,
            PayloadJson = request.PayloadJson
        };

        _dbContext.AdminRequests.Add(entity);
        await Task.CompletedTask;
    }

    public async Task UpdateAsync(AdminRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await _dbContext.AdminRequests
            .FirstOrDefaultAsync(x => x.Id == request.Id, cancellationToken)
            ?? throw new InvalidOperationException($"AdminRequest with ID {request.Id} not found");

        entity.ApprovedByAdminId = request.ApprovedByAdminId;
        entity.Status = request.Status;
        entity.ApprovedAtUtc = request.ApprovedAtUtc;

        _dbContext.AdminRequests.Update(entity);
        await Task.CompletedTask;
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => _dbContext.SaveChangesAsync(cancellationToken);

    private static AdminRequest MapToDomain(AdminRequestEntity entity)
        => new AdminRequest(
            entity.Id,
            entity.EntityType,
            entity.EntityId,
            entity.RequestedByAdminId,
            entity.ApprovedByAdminId,
            entity.Action,
            entity.Reason,
            entity.Status,
            entity.CreatedAtUtc,
            entity.ApprovedAtUtc,
            entity.PayloadJson);

    private static AdminRequestComment MapToComment(AdminRequestCommentEntity entity)
    {
        var author = entity.AuthorAdmin
            ?? throw new InvalidOperationException(
                $"Admin user {entity.AuthorAdminId} was not found for request comment {entity.Id}.");
        var displayName = $"{author.FirstName} {author.LastName}".Trim();

        return new AdminRequestComment(
            entity.Id,
            entity.AdminRequestId,
            entity.AuthorAdminId,
            entity.Text,
            entity.Kind,
            entity.CreatedAtUtc,
            author.UserName,
            string.IsNullOrWhiteSpace(displayName) ? author.UserName : displayName);
    }
}
