using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Interfaces;

public interface IUserRegistrationVerificationStore
{
    Task CreateAsync(
        PendingUserRegistration registration,
        string verificationTokenHash,
        TimeSpan timeToLive,
        CancellationToken cancellationToken = default);

    Task<PendingUserRegistration?> GetAsync(
        Guid registrationId,
        CancellationToken cancellationToken = default);

    Task<PendingUserRegistration?> ConsumeVerificationTokenAsync(
        Guid registrationId,
        string verificationTokenHash,
        CancellationToken cancellationToken = default);

    Task<bool> UpdateVerificationTokenHashAsync(
        Guid registrationId,
        string verificationTokenHash,
        CancellationToken cancellationToken = default);

    Task<bool> TryAcquireResendCooldownAsync(
        Guid registrationId,
        TimeSpan cooldown,
        CancellationToken cancellationToken = default);

    Task DeleteAsync(
        Guid registrationId,
        CancellationToken cancellationToken = default);
}
