namespace TradingPlatform.Core.Enums;

public enum AdminAuditAction
{
    LoginSuccess = 1,
    LoginFailed = 2,
    TwoFactorVerifySuccess = 3,
    TwoFactorVerifyFailed = 4,
    TwoFactorEnabled = 5,
    TwoFactorDisabled = 6,
    BackupCodeUsed = 7,
    BackupCodesRegenerated = 8,
    InvitationGenerated = 9,
    LogoutSuccess = 10,
    SensitiveOperationPerformed = 11,
    SuspiciousActivityDetected = 12,
    AccountLocked = 13,
    AdminRequestCreated = 14,
    AdminRequestApproved = 15,
    AdminRequestRejected = 16,
    AdminRequestCommentAdded = 17,
    UserBlocked = 18,
    UserUnblocked = 19,
    UserDeleted = 20
}
