using TradingPlatform.Core.Models;
using TradingPlatform.Core.Dtos;

namespace TradingPlatform.Core.Interfaces;

public interface IAuditService
{
    Task<UnifiedAuditLogsPageDto> GetUnifiedAuditLogsPagedAsync(
        UnifiedAuditLogQuery query,
        CancellationToken cancellationToken = default);

    Task LogRegistrationAsync(
        RegistrationAuditEvent auditEvent,
        CancellationToken cancellationToken = default);

    Task LogAdminActionAsync(
        AdminAuditEvent auditEvent,
        CancellationToken cancellationToken = default);

    Task LogUserActionAsync(
        UserAuditEvent auditEvent,
        CancellationToken cancellationToken = default);
}
