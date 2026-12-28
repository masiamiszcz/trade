using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Interfaces;

public interface IRegistrationAuditLogRepository
{
    Task AddAsync(RegistrationAuditLog log, CancellationToken cancellationToken = default);

    Task SaveChangesAsync(CancellationToken cancellationToken = default);

    Task<(IEnumerable<RegistrationAuditLog> Items, int TotalCount)> GetPagedAsync(
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default);
}
