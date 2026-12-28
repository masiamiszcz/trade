namespace TradingPlatform.Core.Models;

public sealed record PendingUserRegistration(
    Guid RegistrationId,
    Guid UserId,
    string Username,
    string Email,
    string FirstName,
    string LastName,
    string BaseCurrency,
    string PasswordHash,
    Guid ProcessId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc);
