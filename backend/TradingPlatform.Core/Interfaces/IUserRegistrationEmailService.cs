namespace TradingPlatform.Core.Interfaces;

public interface IUserRegistrationEmailService
{
    Task SendConfirmationAsync(
        string email,
        string firstName,
        string token,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default);
}
