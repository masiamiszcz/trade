namespace TradingPlatform.Core.Enums;

public enum RegistrationAuditAction
{
    InvitationGenerated = 1,
    RegistrationStarted = 2,
    RegistrationCompleted = 3,
    TwoFactorSetupStarted = 4,
    TwoFactorSetupCompleted = 5,
    RegistrationFailed = 6,
    InvitationUsed = 7,
    LoginStarted = 8,
    LoginFailed = 9,
    LoginStepSucceeded = 10,
    LoginSucceeded = 11,
    TwoFactorVerificationFailed = 12,
    TwoFactorVerificationSucceeded = 13,
    LogoutSucceeded = 14,
    BackupCodeUsed = 15,
    TwoFactorVerificationStarted = 16,
    BackupCodesRegenerated = 17,
    EmailVerificationSent = 18,
    EmailVerificationCompleted = 19,
    EmailVerificationFailed = 20
}
