namespace TradingPlatform.Core.Exceptions;

public sealed class UserAccountBlockedException(DateTimeOffset? blockedUntilUtc)
    : UnauthorizedAccessException("User account is blocked.")
{
    public DateTimeOffset? BlockedUntilUtc { get; } = blockedUntilUtc;
    public bool IsPermanent => BlockedUntilUtc is null;
}
