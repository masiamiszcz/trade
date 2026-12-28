using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;

namespace TradingPlatform.Data.Repositories;

public sealed class SqlUnifiedAuditLogRepository : IUnifiedAuditLogRepository
{
    private readonly TradingPlatformDbContext _dbContext;

    public SqlUnifiedAuditLogRepository(TradingPlatformDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<(IReadOnlyList<UnifiedAuditLog> Items, int TotalCount)> GetPagedAsync(
        UnifiedAuditLogQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.Page < 1)
            throw new ArgumentOutOfRangeException(nameof(query.Page));
        if (query.PageSize is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(query.PageSize));
        if (query.Page > int.MaxValue / query.PageSize)
            throw new ArgumentOutOfRangeException(nameof(query.Page));
        if (!string.Equals(query.SortBy, "createdAtUtc", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only timestamp sorting is supported.", nameof(query.SortBy));

        var search = query.Search?.Trim();
        var hasSearchedId = Guid.TryParse(search, out var searchedId);
        var matchesAdminRole = "Admin".Contains(search ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var matchesUserRole = "User".Contains(search ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var matchesUnknownRole = "Unknown".Contains(search ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        var actorIdsMatchingSearch = string.IsNullOrWhiteSpace(search)
            ? Array.Empty<Guid>()
            : await _dbContext.Users
                .AsNoTracking()
                .Where(actor =>
                    actor.UserName.Contains(search)
                    || (matchesUserRole && actor.Role == UserRole.User)
                    || (matchesAdminRole && actor.Role != UserRole.User))
                .Select(actor => actor.Id)
                .ToArrayAsync(cancellationToken);

        var registrations = ApplyRegistrationFilters(
            _dbContext.RegistrationLogs.AsNoTracking(),
            query,
            search,
            actorIdsMatchingSearch,
            matchesUnknownRole,
            hasSearchedId,
            searchedId);
        var administration = ApplyAdministrationFilters(
            _dbContext.AdminAuditLogs.AsNoTracking(),
            query,
            search,
            actorIdsMatchingSearch,
            matchesAdminRole,
            hasSearchedId,
            searchedId);
        var users = ApplyUserFilters(
            _dbContext.AuditLogs.AsNoTracking(),
            query,
            search,
            actorIdsMatchingSearch,
            hasSearchedId,
            searchedId);

        var totalCount = await registrations.CountAsync(cancellationToken);
        totalCount += await administration.CountAsync(cancellationToken);
        totalCount += await users.CountAsync(cancellationToken);

        var candidateCount = checked((query.Page - 1) * query.PageSize + query.PageSize);
        var registrationItems = await Order(
                registrations,
                log => log.CreatedAt,
                log => log.Id,
                query.SortDescending)
            .Take(candidateCount)
            .Select(log => new UnifiedAuditLog(
                log.Id,
                "Registration",
                log.Action,
                log.UserId,
                null,
                "Unknown",
                log.Outcome,
                null,
                null,
                log.ProcessId,
                null,
                log.ErrorCode,
                log.CreatedAt,
                log.IpAddress,
                log.UserAgent,
                log.Details))
            .ToListAsync(cancellationToken);
        var administrationItems = await Order(
                administration,
                log => log.CreatedAt,
                log => log.Id,
                query.SortDescending)
            .Take(candidateCount)
            .Select(log => new UnifiedAuditLog(
                log.Id,
                "Administration",
                log.Action,
                log.AdminId,
                null,
                "Admin",
                log.Outcome,
                log.TargetType,
                log.TargetId,
                null,
                log.RequestId,
                log.ErrorCode,
                log.CreatedAt,
                log.IpAddress,
                log.UserAgent,
                log.Details))
            .ToListAsync(cancellationToken);
        var userItems = await Order(
                users,
                log => log.CreatedAtUtc,
                log => log.Id,
                query.SortDescending)
            .Take(candidateCount)
            .Select(log => new UnifiedAuditLog(
                log.Id,
                "User",
                log.Action,
                log.UserId,
                null,
                "Unknown",
                log.Outcome,
                log.EntityType,
                log.EntityId,
                log.ProcessId,
                null,
                log.ErrorCode,
                log.CreatedAtUtc,
                log.IpAddress,
                log.UserAgent,
                log.Details))
            .ToListAsync(cancellationToken);

        var candidates = registrationItems
            .Concat(administrationItems)
            .Concat(userItems);
        var orderedCandidates = query.SortDescending
            ? candidates.OrderByDescending(log => log.CreatedAtUtc)
                .ThenByDescending(log => log.Id)
                .ThenByDescending(log => log.Category)
            : candidates.OrderBy(log => log.CreatedAtUtc)
                .ThenByDescending(log => log.Id)
                .ThenByDescending(log => log.Category);
        var rows = orderedCandidates
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToArray();

        var actorIds = rows
            .Where(log => log.ActorId.HasValue)
            .Select(log => log.ActorId!.Value)
            .Distinct()
            .ToArray();
        var actors = await _dbContext.Users
            .AsNoTracking()
            .Where(actor => actorIds.Contains(actor.Id))
            .Select(actor => new { actor.Id, actor.UserName, actor.Role })
            .ToDictionaryAsync(actor => actor.Id, cancellationToken);
        var items = rows.Select(log =>
        {
            if (log.ActorId is not { } actorId || !actors.TryGetValue(actorId, out var actor))
                return log;

            return log with
            {
                ActorName = actor.UserName,
                ActorRole = log.Category == "Administration" || actor.Role != UserRole.User
                    ? "Admin"
                    : "User"
            };
        }).ToArray();

        return (items, totalCount);
    }

    private static IQueryable<RegistrationLogEntity> ApplyRegistrationFilters(
        IQueryable<RegistrationLogEntity> query,
        UnifiedAuditLogQuery filter,
        string? search,
        Guid[] actorIdsMatchingSearch,
        bool matchesUnknownRole,
        bool hasSearchedId,
        Guid searchedId)
    {
        if (filter.Category is not null && filter.Category != "Registration")
            return query.Where(_ => false);

        if (filter.Outcome is { } outcome)
            query = query.Where(log => log.Outcome == outcome);

        if (filter.FromUtc is { } fromUtc)
            query = query.Where(log => log.CreatedAt >= fromUtc);

        if (filter.ToUtc is { } toUtc)
            query = query.Where(log => log.CreatedAt <= toUtc);

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(log =>
                log.Action.Contains(search)
                || (log.ErrorCode != null && log.ErrorCode.Contains(search))
                || (log.Details != null && log.Details.Contains(search))
                || (log.UserId.HasValue && actorIdsMatchingSearch.Contains(log.UserId.Value))
                || (!log.UserId.HasValue && matchesUnknownRole)
                || (hasSearchedId && (
                    log.UserId == searchedId
                    || log.ProcessId == searchedId)));
        }

        return query;
    }

    private static IQueryable<AdminAuditLogEntity> ApplyAdministrationFilters(
        IQueryable<AdminAuditLogEntity> query,
        UnifiedAuditLogQuery filter,
        string? search,
        Guid[] actorIdsMatchingSearch,
        bool matchesAdminRole,
        bool hasSearchedId,
        Guid searchedId)
    {
        if (filter.Category is not null && filter.Category != "Administration")
            return query.Where(_ => false);

        if (filter.Outcome is { } outcome)
            query = query.Where(log => log.Outcome == outcome);

        if (filter.FromUtc is { } fromUtc)
            query = query.Where(log => log.CreatedAt >= fromUtc);

        if (filter.ToUtc is { } toUtc)
            query = query.Where(log => log.CreatedAt <= toUtc);

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(log =>
                log.Action.Contains(search)
                || (log.TargetType != null && log.TargetType.Contains(search))
                || (log.ErrorCode != null && log.ErrorCode.Contains(search))
                || (log.Details != null && log.Details.Contains(search))
                || actorIdsMatchingSearch.Contains(log.AdminId)
                || matchesAdminRole
                || (hasSearchedId && (
                    log.AdminId == searchedId
                    || log.TargetId == searchedId
                    || log.RequestId == searchedId)));
        }

        return query;
    }

    private static IQueryable<AuditLogEntity> ApplyUserFilters(
        IQueryable<AuditLogEntity> query,
        UnifiedAuditLogQuery filter,
        string? search,
        Guid[] actorIdsMatchingSearch,
        bool hasSearchedId,
        Guid searchedId)
    {
        if (filter.Category is not null && filter.Category != "User")
            return query.Where(_ => false);

        if (filter.Outcome is { } outcome)
            query = query.Where(log => log.Outcome == outcome);

        if (filter.FromUtc is { } fromUtc)
            query = query.Where(log => log.CreatedAtUtc >= fromUtc);

        if (filter.ToUtc is { } toUtc)
            query = query.Where(log => log.CreatedAtUtc <= toUtc);

        if (!string.IsNullOrWhiteSpace(search))
        {
            query = query.Where(log =>
                log.Action.Contains(search)
                || (log.EntityType != null && log.EntityType.Contains(search))
                || (log.ErrorCode != null && log.ErrorCode.Contains(search))
                || log.Details.Contains(search)
                || actorIdsMatchingSearch.Contains(log.UserId)
                || (hasSearchedId && (
                    log.UserId == searchedId
                    || log.EntityId == searchedId
                    || log.ProcessId == searchedId)));
        }

        return query;
    }

    private static IOrderedQueryable<TEntity> Order<TEntity>(
        IQueryable<TEntity> query,
        Expression<Func<TEntity, DateTimeOffset>> createdAtSelector,
        Expression<Func<TEntity, Guid>> idSelector,
        bool descending)
    {
        var orderedQuery = descending
            ? query.OrderByDescending(createdAtSelector)
            : query.OrderBy(createdAtSelector);

        return orderedQuery.ThenByDescending(idSelector);
    }
}
