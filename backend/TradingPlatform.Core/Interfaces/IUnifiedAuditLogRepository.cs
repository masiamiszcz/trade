using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Interfaces;

public interface IUnifiedAuditLogRepository
{
    Task<(IReadOnlyList<UnifiedAuditLog> Items, int TotalCount)> GetPagedAsync(
        UnifiedAuditLogQuery query,
        CancellationToken cancellationToken = default);
}
