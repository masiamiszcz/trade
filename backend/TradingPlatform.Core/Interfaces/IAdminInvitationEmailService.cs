namespace TradingPlatform.Core.Interfaces;

public interface IAdminInvitationEmailService
{
    Task SendInvitationAsync(
        string email,
        string firstName,
        string invitationToken,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default);
}
