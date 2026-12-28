using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Services;

public sealed class AuditService : IAuditService
{
    private readonly IRegistrationAuditLogRepository _registrationRepository;
    private readonly IAdminAuditLogRepository _adminRepository;
    private readonly IAuditLogRepository _userRepository;
    private readonly IUnifiedAuditLogRepository _unifiedRepository;
    private readonly IServiceScopeFactory? _scopeFactory;

    public AuditService(
        IRegistrationAuditLogRepository registrationRepository,
        IAdminAuditLogRepository adminRepository,
        IAuditLogRepository userRepository,
        IUnifiedAuditLogRepository unifiedRepository,
        IServiceScopeFactory? scopeFactory = null)
    {
        _registrationRepository = registrationRepository ?? throw new ArgumentNullException(nameof(registrationRepository));
        _adminRepository = adminRepository ?? throw new ArgumentNullException(nameof(adminRepository));
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _unifiedRepository = unifiedRepository ?? throw new ArgumentNullException(nameof(unifiedRepository));
        _scopeFactory = scopeFactory;
    }

    public async Task<UnifiedAuditLogsPageDto> GetUnifiedAuditLogsPagedAsync(
        UnifiedAuditLogQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.FromUtc > query.ToUtc)
            throw new ArgumentException("The start date must not be after the end date.", nameof(query));

        var (items, totalCount) = await _unifiedRepository.GetPagedAsync(query, cancellationToken);
        var totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)query.PageSize));

        return new UnifiedAuditLogsPageDto(
            items.Select(log => new UnifiedAuditLogDto(
                log.Id,
                log.Category,
                log.Action,
                log.ActorId,
                log.ActorName,
                log.ActorRole,
                log.Outcome.ToString(),
                log.TargetType,
                log.TargetId,
                log.Category == "Registration" ? null : log.ProcessId,
                log.RequestId,
                log.ErrorCode,
                log.CreatedAtUtc,
                log.IpAddress,
                log.UserAgent,
                log.Details)).ToArray(),
            totalCount,
            query.Page,
            query.PageSize,
            totalPages);
    }

    public async Task LogRegistrationAsync(
        RegistrationAuditEvent auditEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);

        var log = new RegistrationAuditLog(
            Guid.NewGuid(),
            auditEvent.UserId is { } userId && userId != Guid.Empty ? userId : null,
            auditEvent.ProcessId is { } processId && processId != Guid.Empty ? processId : Guid.NewGuid(),
            auditEvent.Action.ToString(),
            auditEvent.Outcome,
            HashIdentifier(auditEvent.SubjectIdentifier),
            Limit(auditEvent.IpAddress, 45),
            Limit(auditEvent.UserAgent, 1000),
            Limit(auditEvent.ErrorCode, 100),
            DateTimeOffset.UtcNow,
            SerializeDetails(auditEvent.Details));

        if (IsFailure(auditEvent.Outcome) && _scopeFactory is not null)
        {
            using var scope = _scopeFactory.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IRegistrationAuditLogRepository>();
            await repository.AddAsync(log, cancellationToken);
            await repository.SaveChangesAsync(cancellationToken);
            return;
        }

        await _registrationRepository.AddAsync(log, cancellationToken);
        await _registrationRepository.SaveChangesAsync(cancellationToken);
    }

    public async Task LogAdminActionAsync(
        AdminAuditEvent auditEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        if (auditEvent.AdminId == Guid.Empty)
            throw new ArgumentException("Admin ID must be a non-empty GUID.", nameof(auditEvent));

        var log = new AdminAuditLog(
            Guid.NewGuid(),
            auditEvent.AdminId,
            auditEvent.Action.ToString(),
            auditEvent.Outcome,
            Limit(auditEvent.TargetType, 100),
            auditEvent.TargetId,
            auditEvent.RequestId,
            Limit(auditEvent.ErrorCode, 100),
            Limit(auditEvent.IpAddress, 45),
            Limit(auditEvent.UserAgent, 1000),
            DateTimeOffset.UtcNow,
            SerializeDetails(auditEvent.Details));

        if (IsFailure(auditEvent.Outcome) && _scopeFactory is not null)
        {
            using var scope = _scopeFactory.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IAdminAuditLogRepository>();
            await repository.AddAsync(log, cancellationToken);
            await repository.SaveChangesAsync(cancellationToken);
            return;
        }

        await _adminRepository.AddAsync(log, cancellationToken);
        await _adminRepository.SaveChangesAsync(cancellationToken);
    }

    public async Task LogUserActionAsync(
        UserAuditEvent auditEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(auditEvent);
        if (auditEvent.UserId == Guid.Empty)
            throw new ArgumentException("User ID must be a non-empty GUID.", nameof(auditEvent));
        if (string.IsNullOrWhiteSpace(auditEvent.Action))
            throw new ArgumentException("Action is required.", nameof(auditEvent));

        var log = new AuditLog(
            Guid.NewGuid(),
            auditEvent.UserId,
            Limit(auditEvent.Action, 100)!,
            auditEvent.Outcome,
            Limit(auditEvent.EntityType, 100),
            auditEvent.EntityId,
            auditEvent.ProcessId is { } processId && processId != Guid.Empty ? processId : Guid.NewGuid(),
            Limit(auditEvent.ErrorCode, 100),
            SerializeDetails(auditEvent.Details) ?? "{}",
            Limit(auditEvent.IpAddress, 45),
            Limit(auditEvent.UserAgent, 1000),
            DateTimeOffset.UtcNow);

        if (IsFailure(auditEvent.Outcome) && _scopeFactory is not null)
        {
            using var scope = _scopeFactory.CreateScope();
            var repository = scope.ServiceProvider.GetRequiredService<IAuditLogRepository>();
            await repository.AddAsync(log, cancellationToken);
            await repository.SaveChangesAsync(cancellationToken);
            return;
        }

        await _userRepository.AddAsync(log, cancellationToken);
        await _userRepository.SaveChangesAsync(cancellationToken);
    }

    private static bool IsFailure(AuditOutcome outcome)
        => outcome is AuditOutcome.Failed or AuditOutcome.Rejected;

    private static string? HashIdentifier(string? identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier))
            return null;

        var normalized = identifier.Trim().ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(normalized))).ToLowerInvariant();
    }

    private static string? SerializeDetails(object? details)
        => details is null ? null : JsonSerializer.Serialize(details);

    private static string? Limit(string? value, int maxLength)
    {
        if (value is null || value.Length <= maxLength)
            return value;

        return value[..maxLength];
    }
}
