using AutoMapper;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Exceptions;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Data.Services;

/// <summary>
/// User authentication service with mandatory 2FA during registration
/// 
/// KEY DIFFERENCE FROM ADMIN:
/// - User 2FA is MANDATORY during registration but OPTIONAL for login
/// - Registration is 2-step: Step 1 validates data, Step 2 creates account
/// - Admin 2FA is mandatory after registration (login fails without it)
/// 
/// REGISTRATION FLOW:
/// 1. RegisterInitialAsync() → validate and send an email confirmation link (NO USER IN DB)
/// 2. ConfirmRegistrationEmailAsync() → consume the link and return the 2FA setup QR
/// 3. RegisterCompleteInternalAsync() → verify 2FA, CREATE USER, return final token
/// </summary>
public sealed class UserAuthService : IUserAuthService
{
    private readonly IUserRepository _userRepository;
    private readonly IAccountService _accountService;
    private readonly ITwoFactorService _twoFactorService;
    private readonly IEncryptionService _encryptionService;
    private readonly IJwtTokenGenerator _jwtTokenGenerator;
    private readonly IRedisSessionService _redisSessionService;
    private readonly IUserRegistrationVerificationStore _registrationVerificationStore;
    private readonly IUserRegistrationEmailService _registrationEmailService;
    private readonly IValidator<RegisterRequest> _registerValidator;
    private readonly IMapper _mapper;
    private readonly PasswordHasher<User> _passwordHasher = new();
    private readonly ILogger<UserAuthService> _logger;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IAuditService _auditService;

    // Constants for rate limiting
    private const int MaxFailedAttempts = 5;
    private const int LockoutDurationSeconds = 300; // 5 minutes
    private const int SessionTimeoutSeconds = 600; // 10 minutes
    private const int EmailVerificationTimeoutSeconds = 86400; // 24 hours
    private const int EmailResendCooldownSeconds = 60;
    private const int RegistrationIpAttemptLimit = 10;
    private const int RegistrationIpAttemptWindowSeconds = 3600;
    private const int LoginIpAttemptLimit = 30;
    private const int LoginIdentityAttemptLimit = 10;
    private const int LoginAttemptWindowSeconds = 900;

    public UserAuthService(
        IUserRepository userRepository,
        IAccountService accountService,
        ITwoFactorService twoFactorService,
        IEncryptionService encryptionService,
        IJwtTokenGenerator jwtTokenGenerator,
        IRedisSessionService redisSessionService,
        IUserRegistrationVerificationStore registrationVerificationStore,
        IUserRegistrationEmailService registrationEmailService,
        IValidator<RegisterRequest> registerValidator,
        IMapper mapper,
        ILogger<UserAuthService> logger,
        IHttpContextAccessor httpContextAccessor,
        IAuditService auditService)
    {
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _accountService = accountService ?? throw new ArgumentNullException(nameof(accountService));
        _twoFactorService = twoFactorService ?? throw new ArgumentNullException(nameof(twoFactorService));
        _encryptionService = encryptionService ?? throw new ArgumentNullException(nameof(encryptionService));
        _jwtTokenGenerator = jwtTokenGenerator ?? throw new ArgumentNullException(nameof(jwtTokenGenerator));
        _redisSessionService = redisSessionService ?? throw new ArgumentNullException(nameof(redisSessionService));
        _registrationVerificationStore = registrationVerificationStore ?? throw new ArgumentNullException(nameof(registrationVerificationStore));
        _registrationEmailService = registrationEmailService ?? throw new ArgumentNullException(nameof(registrationEmailService));
        _registerValidator = registerValidator ?? throw new ArgumentNullException(nameof(registerValidator));
        _mapper = mapper ?? throw new ArgumentNullException(nameof(mapper));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _httpContextAccessor = httpContextAccessor ?? throw new ArgumentNullException(nameof(httpContextAccessor));
        _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
    }

    private string GetRequestIpAddress() =>
        _httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private string GetRequestUserAgent() =>
        _httpContextAccessor.HttpContext?.Request.Headers["User-Agent"].ToString() ?? "unknown";

    private async Task LogAuditAsync(
        Guid actorId,
        string action,
        string? entityType,
        Guid? entityId,
        string details,
        CancellationToken cancellationToken,
        string? subjectIdentifier = null,
        Guid? processId = null)
    {
        var (registrationAction, outcome) = action switch
        {
            "USER_LOGIN_FAILED" => (RegistrationAuditAction.LoginFailed, AuditOutcome.Failed),
            "USER_LOGIN_STEP1_SUCCESS" => (RegistrationAuditAction.LoginStepSucceeded, AuditOutcome.Succeeded),
            "USER_LOGIN_SUCCESS" => (RegistrationAuditAction.LoginSucceeded, AuditOutcome.Succeeded),
            "USER_2FA_VERIFY_FAILED" => (RegistrationAuditAction.TwoFactorVerificationFailed, AuditOutcome.Failed),
            "USER_2FA_VERIFY_SUCCESS" => (RegistrationAuditAction.TwoFactorVerificationSucceeded, AuditOutcome.Succeeded),
            "USER_LOGOUT_SUCCESS" => (RegistrationAuditAction.LogoutSucceeded, AuditOutcome.Succeeded),
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unsupported registration audit action.")
        };

        await LogRegistrationEventAsync(
            actorId == Guid.Empty ? null : actorId,
            registrationAction,
            outcome,
            subjectIdentifier,
            null,
            new { EntityType = entityType, EntityId = entityId, Message = details },
            cancellationToken,
            processId);
    }

    private Task LogRegistrationEventAsync(
        Guid? userId,
        RegistrationAuditAction action,
        AuditOutcome outcome,
        string? subjectIdentifier,
        string? errorCode,
        object? details,
        CancellationToken cancellationToken,
        Guid? processId = null)
        => _auditService.LogRegistrationAsync(
            new RegistrationAuditEvent(
                userId,
                processId,
                action,
                outcome,
                SubjectIdentifier: subjectIdentifier,
                IpAddress: GetRequestIpAddress(),
                UserAgent: GetRequestUserAgent(),
                ErrorCode: errorCode,
                Details: details),
            cancellationToken);

    private async Task CleanupRegistrationSessionsAsync(string sessionId, CancellationToken cancellationToken)
    {
        foreach (var id in new[] { sessionId, $"2fa_session:{sessionId}" })
        {
            try
            {
                await _redisSessionService.DeleteSessionAsync(id, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error cleaning up registration session {SessionId}", id);
            }
        }
    }

    /// <summary>
    /// REGISTRATION STEP 1:
    /// Validate registration data and send a one-time email confirmation link.
    /// No TOTP secret, temporary JWT, or database user is created at this stage.
    /// </summary>
    public async Task<UserRegistrationEmailSentResponse> RegisterInitialAsync(
        string username,
        string email,
        string firstName,
        string lastName,
        string password,
        string baseCurrency,
        CancellationToken cancellationToken = default)
    {
        var processId = Guid.NewGuid();
        await LogRegistrationEventAsync(
            null,
            RegistrationAuditAction.RegistrationStarted,
            AuditOutcome.Started,
            email,
            null,
            null,
            cancellationToken,
            processId);

        if (string.IsNullOrWhiteSpace(username))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, email, "USERNAME_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Username is required", nameof(username));
        }
        if (string.IsNullOrWhiteSpace(email))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, null, "EMAIL_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Email is required", nameof(email));
        }
        if (string.IsNullOrWhiteSpace(password))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, email, "PASSWORD_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Password is required", nameof(password));
        }

        Guid? registrationId = null;
        try
        {
            // Validate registration data using FluentValidation
            var registerRequest = new RegisterRequest(
                UserName: username,
                Email: email,
                FirstName: firstName,
                LastName: lastName,
                Password: password,
                BaseCurrency: baseCurrency);

            var validationResult = await _registerValidator.ValidateAsync(registerRequest, cancellationToken);
            if (!validationResult.IsValid)
            {
                var errorMessage = string.Join(" ", validationResult.Errors.Select(e => e.ErrorMessage));
                _logger.LogWarning("Registration validation failed: {Error}", errorMessage);
                throw new ArgumentException(errorMessage);
            }

            // Check username uniqueness
            var existingByUserName = await _userRepository.GetByUserNameAsync(username, cancellationToken);
            if (existingByUserName is not null)
            {
                _logger.LogWarning("Registration failed: username '{Username}' already taken", username);
                throw new InvalidOperationException("Username is already taken");
            }

            // Check email uniqueness
            var existingByEmail = await _userRepository.GetByEmailAsync(email, cancellationToken);
            if (existingByEmail is not null)
            {
                _logger.LogWarning("Registration failed: email '{Email}' already registered", email);
                throw new InvalidOperationException("Email is already registered");
            }

            var hashedIpAddress = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(GetRequestIpAddress()))).ToLowerInvariant();
            var registrationAttempts = await _redisSessionService.IncrementCounterAsync(
                $"auth:user-registration:ip:{hashedIpAddress}",
                RegistrationIpAttemptWindowSeconds,
                cancellationToken);
            if (registrationAttempts > RegistrationIpAttemptLimit)
                throw new InvalidOperationException("Too many registration attempts. Please try again later.");

            var tempUserId = Guid.NewGuid();
            var tempUser = new User(
                Id: tempUserId,
                UserName: username.Trim(),
                Email: email.Trim(),
                FirstName: firstName.Trim(),
                LastName: lastName.Trim(),
                Role: UserRole.User,
                EmailConfirmed: false,
                TwoFactorEnabled: false, // Will be true after 2FA verification
                TwoFactorSecret: string.Empty, // Will be encrypted and saved in Step 2
                BackupCodes: string.Empty, // Will be saved in Step 2
                Status: UserStatus.Active,
                BaseCurrency: baseCurrency.ToUpper(),
                CreatedAtUtc: DateTimeOffset.UtcNow,
                // 🔥 NEW FIELDS
                BlockedUntilUtc: null,
                BlockReason: null,
                DeletedAtUtc: null
            );
            var passwordHash = _passwordHasher.HashPassword(tempUser, password);
            registrationId = Guid.NewGuid();
            var expiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(EmailVerificationTimeoutSeconds);
            var verificationSecret = RandomNumberGenerator.GetBytes(32);
            var verificationToken = $"{registrationId.Value:N}.{WebEncoders.Base64UrlEncode(verificationSecret)}";
            var verificationTokenHash = Convert.ToHexString(SHA256.HashData(verificationSecret)).ToLowerInvariant();
            var pendingRegistration = new PendingUserRegistration(
                RegistrationId: registrationId.Value,
                UserId: tempUserId,
                Username: username.Trim(),
                Email: email.Trim(),
                FirstName: firstName.Trim(),
                LastName: lastName.Trim(),
                BaseCurrency: baseCurrency.ToUpperInvariant(),
                PasswordHash: passwordHash,
                ProcessId: processId,
                CreatedAtUtc: DateTimeOffset.UtcNow,
                ExpiresAtUtc: expiresAtUtc);

            await _registrationVerificationStore.CreateAsync(
                pendingRegistration,
                verificationTokenHash,
                TimeSpan.FromSeconds(EmailVerificationTimeoutSeconds),
                cancellationToken);
            await _registrationEmailService.SendConfirmationAsync(
                pendingRegistration.Email,
                pendingRegistration.FirstName,
                verificationToken,
                expiresAtUtc,
                cancellationToken);

            _logger.LogInformation(
                "Registration confirmation sent for pending registration {RegistrationId}",
                registrationId.Value);
            await LogRegistrationEventAsync(
                null,
                RegistrationAuditAction.EmailVerificationSent,
                AuditOutcome.Succeeded,
                pendingRegistration.Email,
                null,
                new { RegistrationId = registrationId.Value },
                cancellationToken,
                processId);

            return new UserRegistrationEmailSentResponse(
                registrationId.Value,
                expiresAtUtc,
                "Wysłaliśmy link potwierdzający na podany adres e-mail.");
        }
        catch (ArgumentException)
        {
            if (registrationId.HasValue)
                await CleanupPendingRegistrationAsync(registrationId.Value, cancellationToken);
            await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, email, "REGISTRATION_VALIDATION_FAILED", null, cancellationToken, processId);
            throw;
        }
        catch (InvalidOperationException)
        {
            if (registrationId.HasValue)
                await CleanupPendingRegistrationAsync(registrationId.Value, cancellationToken);
            await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, email, "REGISTRATION_REJECTED", null, cancellationToken, processId);
            throw;
        }
        catch (Exception ex)
        {
            if (registrationId.HasValue)
                await CleanupPendingRegistrationAsync(registrationId.Value, cancellationToken);
            await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, email, "REGISTRATION_ERROR", null, cancellationToken, processId);
            _logger.LogError(ex, "Registration STEP 1 error for user '{Username}'", username);
            throw new InvalidOperationException("Registration failed", ex);
        }
    }

    public async Task<UserRegistrationInitialResponse> ConfirmRegistrationEmailAsync(
        string token,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseVerificationToken(token, out var registrationId, out var verificationTokenHash))
        {
            await LogRegistrationEventAsync(
                null,
                RegistrationAuditAction.EmailVerificationFailed,
                AuditOutcome.Failed,
                null,
                "EMAIL_VERIFICATION_TOKEN_INVALID",
                null,
                cancellationToken);
            throw new UnauthorizedAccessException("The email confirmation link is invalid or expired.");
        }

        var pending = await _registrationVerificationStore.ConsumeVerificationTokenAsync(
            registrationId,
            verificationTokenHash,
            cancellationToken);
        if (pending is null)
        {
            await LogRegistrationEventAsync(
                null,
                RegistrationAuditAction.EmailVerificationFailed,
                AuditOutcome.Failed,
                null,
                "EMAIL_VERIFICATION_TOKEN_INVALID",
                null,
                cancellationToken);
            throw new UnauthorizedAccessException("The email confirmation link is invalid, expired, or already used.");
        }

        string? sessionId = null;
        try
        {
            if (await _userRepository.GetByUserNameAsync(pending.Username, cancellationToken) is not null ||
                await _userRepository.GetByEmailAsync(pending.Email, cancellationToken) is not null)
            {
                throw new InvalidOperationException(
                    "This username or email address is no longer available. Please start registration again.");
            }

            var secretDto = _twoFactorService.GenerateSecret();
            var backupCodes = _twoFactorService.GenerateBackupCodes();
            sessionId = Guid.NewGuid().ToString("N");
            var registrationJson = JsonSerializer.Serialize(new
            {
                pending.UserId,
                pending.Username,
                pending.Email,
                pending.FirstName,
                pending.LastName,
                pending.BaseCurrency,
                pending.ProcessId,
                EmailConfirmed = true,
                RegistrationStep = "pending_2fa",
                CreatedAt = pending.CreatedAtUtc
            });

            var mainSessionCreated = await _redisSessionService.CreateSessionAsync(
                sessionId,
                pending.UserId.ToString(),
                registrationJson,
                SessionTimeoutSeconds,
                passwordHash: pending.PasswordHash,
                backupCodes: backupCodes.ToList(),
                ct: cancellationToken);
            if (!mainSessionCreated)
                throw new InvalidOperationException("Could not create the registration 2FA session.");

            var totpSessionCreated = await _redisSessionService.CreateSessionAsync(
                $"2fa_session:{sessionId}",
                pending.UserId.ToString(),
                secretDto.Secret,
                SessionTimeoutSeconds,
                cancellationToken);
            if (!totpSessionCreated)
                throw new InvalidOperationException("Could not create the registration TOTP session.");

            var tempUser = new User(
                Id: pending.UserId,
                UserName: pending.Username,
                Email: pending.Email,
                FirstName: pending.FirstName,
                LastName: pending.LastName,
                Role: UserRole.User,
                EmailConfirmed: true,
                TwoFactorEnabled: false,
                TwoFactorSecret: string.Empty,
                BackupCodes: string.Empty,
                Status: UserStatus.Active,
                BaseCurrency: pending.BaseCurrency,
                CreatedAtUtc: pending.CreatedAtUtc,
                BlockedUntilUtc: null,
                BlockReason: null,
                DeletedAtUtc: null);
            var tempToken = _jwtTokenGenerator.GenerateToken(
                tempUser,
                isTempToken: true,
                context: new TokenContext
                {
                    SessionId = sessionId,
                    TwoFactorRequired = true,
                    TotpSecret = string.Empty,
                    BackupCodes = new List<string>(),
                    Password = string.Empty
                });

            await LogRegistrationEventAsync(
                null,
                RegistrationAuditAction.EmailVerificationCompleted,
                AuditOutcome.Succeeded,
                pending.Email,
                null,
                new { RegistrationId = pending.RegistrationId },
                cancellationToken,
                pending.ProcessId);

            return new UserRegistrationInitialResponse(
                Token: tempToken,
                SessionId: sessionId,
                QrCodeDataUrl: secretDto.QrCodeDataUrl,
                ManualKey: secretDto.Secret,
                Message: "Adres e-mail potwierdzony. Zeskanuj kod QR, aby skonfigurować 2FA.");
        }
        catch
        {
            if (sessionId is not null)
                await CleanupRegistrationSessionsAsync(sessionId, cancellationToken);
            await LogRegistrationEventAsync(
                null,
                RegistrationAuditAction.RegistrationFailed,
                AuditOutcome.Failed,
                pending.Email,
                "REGISTRATION_AFTER_EMAIL_CONFIRMATION_FAILED",
                null,
                cancellationToken,
                pending.ProcessId);
            throw;
        }
    }

    public async Task<UserRegistrationEmailSentResponse> ResendRegistrationConfirmationAsync(
        Guid registrationId,
        CancellationToken cancellationToken = default)
    {
        var pending = await _registrationVerificationStore.GetAsync(registrationId, cancellationToken)
            ?? throw new UnauthorizedAccessException("The registration has expired. Please start again.");

        if (!await _registrationVerificationStore.TryAcquireResendCooldownAsync(
                registrationId,
                TimeSpan.FromSeconds(EmailResendCooldownSeconds),
                cancellationToken))
        {
            throw new InvalidOperationException("Please wait before requesting another confirmation email.");
        }

        var verificationSecret = RandomNumberGenerator.GetBytes(32);
        var verificationToken = $"{registrationId:N}.{WebEncoders.Base64UrlEncode(verificationSecret)}";
        var verificationTokenHash = Convert.ToHexString(SHA256.HashData(verificationSecret)).ToLowerInvariant();

        if (!await _registrationVerificationStore.UpdateVerificationTokenHashAsync(
                registrationId,
                verificationTokenHash,
                cancellationToken))
        {
            throw new UnauthorizedAccessException("The registration has expired. Please start again.");
        }

        await _registrationEmailService.SendConfirmationAsync(
            pending.Email,
            pending.FirstName,
            verificationToken,
            pending.ExpiresAtUtc,
            cancellationToken);

        await LogRegistrationEventAsync(
            null,
            RegistrationAuditAction.EmailVerificationSent,
            AuditOutcome.Succeeded,
            pending.Email,
            null,
            new { RegistrationId = registrationId, Resent = true },
            cancellationToken,
            pending.ProcessId);

        return new UserRegistrationEmailSentResponse(
            registrationId,
            pending.ExpiresAtUtc,
            "Jeśli rejestracja nadal oczekuje na potwierdzenie, wysłaliśmy nowy link.");
    }

    private static bool TryParseVerificationToken(
        string token,
        out Guid registrationId,
        out string verificationTokenHash)
    {
        registrationId = Guid.Empty;
        verificationTokenHash = string.Empty;
        if (string.IsNullOrWhiteSpace(token))
            return false;

        var separatorIndex = token.IndexOf('.');
        if (separatorIndex <= 0 ||
            !Guid.TryParseExact(token[..separatorIndex], "N", out registrationId))
            return false;

        try
        {
            var secret = WebEncoders.Base64UrlDecode(token[(separatorIndex + 1)..]);
            if (secret.Length != 32)
                return false;

            verificationTokenHash = Convert.ToHexString(SHA256.HashData(secret)).ToLowerInvariant();
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private async Task CleanupPendingRegistrationAsync(
        Guid registrationId,
        CancellationToken cancellationToken)
    {
        try
        {
            await _registrationVerificationStore.DeleteAsync(registrationId, cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Failed to clean up pending registration {RegistrationId}", registrationId);
        }
    }

    /// <summary>
    /// REGISTRATION STEP 3:
    /// User provides 2FA code from authenticator
    /// - Verifies code against generated secret
    /// - If valid: CREATES USER in database
    /// - Saves encrypted TOTP secret and backup codes
    /// - Creates main account with initial balance
    /// - Returns final JWT token (60 min) - user is now fully registered
    /// </summary>
    public async Task<UserRegistrationCompleteResponse> RegisterCompleteAsync(
        string sessionId,
        string code,
        CancellationToken cancellationToken = default)
    {
        var processId = Guid.TryParse(sessionId, out var parsedProcessId)
            ? parsedProcessId
            : Guid.NewGuid();
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, null, "SESSION_ID_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Session ID is required", nameof(sessionId));
        }
        if (string.IsNullOrWhiteSpace(code))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.TwoFactorVerificationFailed, AuditOutcome.Failed, null, "CODE_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Code is required", nameof(code));
        }

        try
        {
            // NOTE: In production, sessionId would be looked up in Redis/session store
            // For now, we require the temp token to be sent in Authorization header by frontend
            // The token validation happens in controller through [Authorize] attribute
            
            // This is a simplified implementation - in real scenario:
            // 1. Controller extracts token from header
            // 2. Framework validates token through [Authorize] filter
            // 3. Controller extracts userId and secret from claims
            // 4. Calls this method with extracted data
            
            // For now, throwing to indicate this requires proper integration
            throw new InvalidOperationException(
                "RegisterCompleteAsync requires token extraction from JWT claims in controller. " +
                "Controller should extract userId and totp_secret from JWT and pass them explicitly.");
        }
        catch (Exception ex)
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, null, "REGISTER_COMPLETE_UNSUPPORTED", null, cancellationToken, processId);
            _logger.LogError(ex, "Registration STEP 2 error for session '{SessionId}'", sessionId);
            throw new InvalidOperationException("2FA verification failed 1", ex);
        }
    }

    /// <summary>
    /// REGISTRATION STEP 2 (Complete - with Redis session lookup)
    /// This is called from controller after JWT token validation
    /// 
    /// Flow:
    /// 1. Retrieve TOTP secret from Redis using sessionId
    /// 2. Check rate limiting (max 5 attempts, then lockout)
    /// 3. Verify 2FA code
    /// 4. If valid: create user + delete Redis session
    /// 5. If invalid: increment attempts + possibly lock
    /// </summary>
    /// <summary>
    /// Complete user registration Step 2: Verify 2FA code and create account
    /// Overload that retrieves password + backup codes + registration data from Redis using sessionId
    /// ✅ SECURE: Password + codes + registration data never leave server, never in JWT
    /// </summary>
    public async Task<UserRegistrationCompleteResponse> RegisterCompleteInternalAsync(
        Guid userId,
        string username,
        string email,
        string firstName,
        string lastName,
        string baseCurrency,
        string code,
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        Guid? processId = Guid.TryParse(sessionId, out var parsedProcessId)
            ? parsedProcessId
            : null;
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, email, "SESSION_ID_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Session ID is required", nameof(sessionId));
        }
        if (string.IsNullOrWhiteSpace(code))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.TwoFactorVerificationFailed, AuditOutcome.Failed, email, "CODE_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Code is required", nameof(code));
        }

        var delegated = false;
        try
        {
            // Retrieve main session from Redis (contains registration data, password, backup codes)
            var mainSession = await _redisSessionService.GetSessionAsync(sessionId, cancellationToken);
            if (mainSession == null)
                throw new UnauthorizedAccessException("2FA session expired or invalid");
            using (var registrationDocument = JsonDocument.Parse(mainSession.TotpSecret))
            {
                var registrationData = registrationDocument.RootElement;
                if (!registrationData.TryGetProperty("EmailConfirmed", out var emailConfirmed) ||
                    !emailConfirmed.GetBoolean())
                {
                    throw new UnauthorizedAccessException("Email confirmation is required before 2FA registration.");
                }

                processId = registrationData.GetProperty("ProcessId").GetGuid();
            }

            // Retrieve TOTP secret from separate 2FA session
            var totpSession = await _redisSessionService.GetSessionAsync($"2fa_session:{sessionId}", cancellationToken);
            if (totpSession == null)
                throw new UnauthorizedAccessException("TOTP session not found");

            var totpSecret = totpSession.TotpSecret;

            // Check if session is locked (too many failed attempts)
            var isLocked = await _redisSessionService.IsSessionLockedAsync(sessionId, cancellationToken);
            if (isLocked)
                throw new UnauthorizedAccessException("Session locked due to too many failed attempts. Please try again in 5 minutes.");

            // Get failed attempts count
            var failedAttempts = await _redisSessionService.GetFailedAttemptsAsync(sessionId, cancellationToken);
            if (failedAttempts >= MaxFailedAttempts)
            {
                await _redisSessionService.LockSessionAsync(sessionId, LockoutDurationSeconds, cancellationToken);
                throw new UnauthorizedAccessException($"Maximum 2FA attempts ({MaxFailedAttempts}) exceeded. Account locked for {LockoutDurationSeconds / 60} minutes.");
            }

            // Verify 2FA code using TOTP secret from 2FA session
            if (!_twoFactorService.VerifyCode(totpSecret, code))
            {
                // Increment failed attempts
                var newAttemptCount = await _redisSessionService.IncrementFailedAttemptsAsync(sessionId, cancellationToken);
                
                if (newAttemptCount >= MaxFailedAttempts)
                {
                    await _redisSessionService.LockSessionAsync(sessionId, LockoutDurationSeconds, cancellationToken);
                    throw new UnauthorizedAccessException(
                        $"Invalid 2FA code. Maximum attempts ({MaxFailedAttempts}) exceeded. Account locked for {LockoutDurationSeconds / 60} minutes.");
                }

                throw new ArgumentException(
                    $"Invalid 2FA code. Attempts: {newAttemptCount}/{MaxFailedAttempts}. Session expires in 10 minutes.");
            }

            // Get password and backup codes from main session
            var passwordHash = mainSession.PasswordHash ?? throw new InvalidOperationException("Password hash missing from session");
            var backupCodes = mainSession.BackupCodes ?? throw new InvalidOperationException("Backup codes missing from session");

            // Delegate to the original overload with all parameters explicitly provided
            delegated = true;
            return await RegisterCompleteInternalAsync(
                userId,
                username,
                email,
                firstName,
                lastName,
                baseCurrency,
                code,
                sessionId,
                backupCodes,
                passwordHash,
                cancellationToken,
                processId);
        }
        catch (UnauthorizedAccessException)
        {
            if (!delegated)
                await LogRegistrationEventAsync(null, RegistrationAuditAction.TwoFactorVerificationFailed, AuditOutcome.Failed, email, "TWO_FACTOR_REJECTED", null, cancellationToken, processId);
            throw;
        }
        catch (ArgumentException)
        {
            if (!delegated)
                await LogRegistrationEventAsync(null, RegistrationAuditAction.TwoFactorVerificationFailed, AuditOutcome.Failed, email, "TWO_FACTOR_REJECTED", null, cancellationToken, processId);
            throw;
        }
        catch (InvalidOperationException)
        {
            await CleanupRegistrationSessionsAsync(sessionId, cancellationToken);
            if (!delegated)
                await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, email, "REGISTRATION_REJECTED", null, cancellationToken, processId);
            throw;
        }
        catch (Exception ex)
        {
            await CleanupRegistrationSessionsAsync(sessionId, cancellationToken);
            if (!delegated)
                await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, email, "REGISTRATION_ERROR", null, cancellationToken, processId);
            _logger.LogError(ex, "Error in RegisterCompleteInternalAsync (sessionId variant)");
            throw;
        }
    }

    /// <summary>
    /// Complete user registration Step 3 - original overload with all parameters
    /// Used internally; public API should use sessionId-based overload above
    /// </summary>
    public async Task<UserRegistrationCompleteResponse> RegisterCompleteInternalAsync(
        Guid userId,
        string username,
        string email,
        string firstName,
        string lastName,
        string baseCurrency,
        string code,
        string sessionId,
        List<string> backupCodes,
        string passwordHash,
        CancellationToken cancellationToken = default,
        Guid? processId = null)
    {
        processId ??= Guid.TryParse(sessionId, out var parsedProcessId)
            ? parsedProcessId
            : null;
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, email, "SESSION_ID_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Session ID is required", nameof(sessionId));
        }
        if (string.IsNullOrWhiteSpace(code))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.TwoFactorVerificationFailed, AuditOutcome.Failed, email, "CODE_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Code is required", nameof(code));
        }
        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, email, "PASSWORD_HASH_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Password hash is required", nameof(passwordHash));
        }

        try
        {
            _logger.LogInformation(
                "Registration STEP 2: Verifying 2FA code for user '{Username}', sessionId={SessionId}",
                username, sessionId);

            // 🔐 SECURITY: Get main session (contains registration data, password, backup codes)
            var mainSession = await _redisSessionService.GetSessionAsync(sessionId, cancellationToken);
            if (mainSession == null)
            {
                _logger.LogWarning(
                    "Registration STEP 2: Main session {SessionId} not found or expired for user '{Username}'",
                    sessionId, username);
                throw new UnauthorizedAccessException("Session expired. Please start registration again.");
            }

            // 🔐 SECURITY: Get TOTP secret from SEPARATE 2FA session (NOT from main session!)
            // Main session stores registration JSON in TotpSecret field
            // We need the actual TOTP secret from the 2fa_session:{sessionId} key
            var totpSession = await _redisSessionService.GetSessionAsync($"2fa_session:{sessionId}", cancellationToken);
            if (totpSession == null)
            {
                _logger.LogWarning(
                    "Registration STEP 2: 2FA session for {SessionId} not found for user '{Username}'",
                    sessionId, username);
                throw new UnauthorizedAccessException("2FA session not found. Please restart registration.");
            }

            var totpSecret = totpSession.TotpSecret;

            // Check rate limiting - is session locked?
            var isLocked = await _redisSessionService.IsSessionLockedAsync(sessionId, cancellationToken);
            if (isLocked)
            {
                _logger.LogWarning(
                    "Registration STEP 2: Session {SessionId} is locked (too many failed attempts)",
                    sessionId);
                throw new InvalidOperationException(
                    "Too many failed attempts. Please try again in 5 minutes or restart registration.");
            }

            // Get current attempt count
            var attemptCount = await _redisSessionService.GetFailedAttemptsAsync(sessionId, cancellationToken);
            if (attemptCount >= MaxFailedAttempts)
            {
                // Lock session for 5 minutes
                await _redisSessionService.LockSessionAsync(sessionId, LockoutDurationSeconds, cancellationToken);
                _logger.LogWarning(
                    "Registration STEP 2: Locked session {SessionId} after {Attempts} failed attempts",
                    sessionId, attemptCount);
                throw new InvalidOperationException("Too many failed attempts. Please try again in 5 minutes.");
            }

            // Verify 2FA code against secret from Redis
            if (!_twoFactorService.VerifyCode(totpSecret, code))
            {
                // Increment attempt counter
                var newAttemptCount = await _redisSessionService.IncrementFailedAttemptsAsync(sessionId, cancellationToken);
                _logger.LogWarning(
                    "Registration STEP 2: Invalid 2FA code for user '{Username}', session {SessionId} - " +
                    "attempt {AttemptNumber} of {MaxAttempts}",
                    username, sessionId, newAttemptCount, MaxFailedAttempts);

                if (newAttemptCount >= MaxFailedAttempts)
                {
                    await _redisSessionService.LockSessionAsync(sessionId, LockoutDurationSeconds, cancellationToken);
                    throw new UnauthorizedAccessException(
                        $"Invalid 2FA code (attempt {newAttemptCount}/{MaxFailedAttempts}). " +
                        "Account locked for 5 minutes.");
                }

                throw new UnauthorizedAccessException(
                    $"Invalid 2FA code (attempt {newAttemptCount}/{MaxFailedAttempts})");
            }

            _logger.LogInformation(
                "Registration STEP 2: 2FA code verified for user '{Username}' - creating account",
                username);

            // ✅ Code is valid! Create user in database

            // Encrypt TOTP secret using IEncryptionService
            var encryptedSecret = _encryptionService.Encrypt(totpSecret);

            // Hash and store backup codes as JSON
            var hashedBackupCodes = backupCodes.Select(c => _twoFactorService.HashBackupCode(c)).ToList();
            var hashedBackupCodesJson = System.Text.Json.JsonSerializer.Serialize(hashedBackupCodes);

            // Create user entity
            var user = new User(
                Id: userId,
                UserName: username.Trim(),
                Email: email.Trim(),
                FirstName: firstName.Trim(),
                LastName: lastName.Trim(),
                Role: UserRole.User,
                EmailConfirmed: true,
                TwoFactorEnabled: true, // 2FA is ENABLED after verification
                TwoFactorSecret: encryptedSecret, // Encrypted secret in database
                BackupCodes: hashedBackupCodesJson, // Hashed codes in database
                Status: UserStatus.Active,
                BaseCurrency: baseCurrency.ToUpper(),
                CreatedAtUtc: DateTimeOffset.UtcNow,
                // 🔥 NEW FIELDS
                BlockedUntilUtc: null,
                BlockReason: null,
                DeletedAtUtc: null
            );

            if (await _userRepository.GetByUserNameAsync(user.UserName, cancellationToken) is not null ||
                await _userRepository.GetByEmailAsync(user.Email, cancellationToken) is not null)
            {
                throw new InvalidOperationException(
                    "This username or email address is no longer available. Please start registration again.");
            }

            await _userRepository.AddAsync(user, passwordHash, cancellationToken);
            await _userRepository.SaveChangesAsync(cancellationToken);

            // 🔐 UPDATE LAST LOGIN (registration = first login)
            await _userRepository.UpdateLastLoginAsync(user.Id, DateTimeOffset.UtcNow, cancellationToken);

            _logger.LogInformation("User '{Username}' created with 2FA enabled", username);

            // Create main account with initial balance
            await _accountService.CreateMainAccountAsync(
                user.Id,
                baseCurrency.ToUpper(),
                initialBalance: 10000,
                cancellationToken);
            // 🔐 CLEANUP: Delete sessions from Redis (successful verification)
            await _redisSessionService.DeleteSessionAsync(sessionId, cancellationToken);
            await _redisSessionService.DeleteSessionAsync($"2fa_session:{sessionId}", cancellationToken);
            _logger.LogInformation("Cleaned up Redis sessions for {SessionId}", sessionId);

            _logger.LogInformation("Main account created for user '{UserId}' with balance 10000 {BaseCurrency}", user.Id, baseCurrency);

            // Generate final JWT token (60 min)
            var finalToken = _jwtTokenGenerator.GenerateToken(user, isTempToken: false);
            var expiresAt = DateTimeOffset.UtcNow.AddMinutes(60).ToUnixTimeSeconds();
            await LogRegistrationEventAsync(
                user.Id,
                RegistrationAuditAction.RegistrationCompleted,
                AuditOutcome.Succeeded,
                user.Email,
                null,
                new { user.UserName, user.Role },
                cancellationToken,
                processId);

            _logger.LogInformation("User '{UserId}' fully registered with 2FA enabled", user.Id);

            return new UserRegistrationCompleteResponse(
                Token: finalToken,
                UserId: user.Id,
                Username: user.UserName,
                Email: user.Email,
                ExpiresAt: expiresAt,
                Message: "✅ 2FA verified! Your account is created and 2FA is enabled.",
                BackupCodes: backupCodes);
        }
        catch (UnauthorizedAccessException)
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.TwoFactorVerificationFailed, AuditOutcome.Failed, email, "TWO_FACTOR_REJECTED", null, cancellationToken, processId);
            throw;
        }
        catch (Exception ex)
        {
            await CleanupRegistrationSessionsAsync(sessionId, cancellationToken);
            await LogRegistrationEventAsync(null, RegistrationAuditAction.RegistrationFailed, AuditOutcome.Failed, email, "REGISTRATION_ERROR", null, cancellationToken, processId);

            _logger.LogError(ex, "Registration STEP 2 error for user '{Username}'", username);
            throw new InvalidOperationException("Registration failed", ex);
        }
    }

    /// <summary>
    /// LOGIN STEP 1:
    /// User provides username/email and password
    /// - Verifies password
    /// - Checks 2FA status
    /// 
    /// If 2FA enabled: returns TEMP token (5 min) + sessionId → Frontend shows 2FA code input
    /// If 2FA disabled: returns FINAL token (60 min) → User logs in immediately
    /// </summary>
    public async Task<UserLoginInitialResponse> LoginInitialAsync(
        string userNameOrEmail,
        string password,
        CancellationToken cancellationToken = default)
    {
        var processId = Guid.NewGuid();
        await LogRegistrationEventAsync(
            null,
            RegistrationAuditAction.LoginStarted,
            AuditOutcome.Started,
            userNameOrEmail,
            null,
            null,
            cancellationToken,
            processId);

        if (string.IsNullOrWhiteSpace(userNameOrEmail))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.LoginFailed, AuditOutcome.Failed, null, "IDENTIFIER_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Username or email is required", nameof(userNameOrEmail));
        }
        if (string.IsNullOrWhiteSpace(password))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.LoginFailed, AuditOutcome.Failed, userNameOrEmail, "PASSWORD_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Password is required", nameof(password));
        }

        try
        {
            var normalizedIdentifier = userNameOrEmail.Trim().ToUpperInvariant();
            var hashedIdentifier = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(normalizedIdentifier))).ToLowerInvariant();
            var hashedIpAddress = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(GetRequestIpAddress()))).ToLowerInvariant();
            var identityCounterKey = $"auth:user-login:identity:{hashedIdentifier}";
            var ipCounterKey = $"auth:user-login:ip:{hashedIpAddress}";
            var identityAttempts = await _redisSessionService.IncrementCounterAsync(
                identityCounterKey, LoginAttemptWindowSeconds, cancellationToken);
            var ipAttempts = await _redisSessionService.IncrementCounterAsync(
                ipCounterKey, LoginAttemptWindowSeconds, cancellationToken);

            if (identityAttempts > LoginIdentityAttemptLimit || ipAttempts > LoginIpAttemptLimit)
            {
                _logger.LogWarning("User login rate limit reached for an account or IP address.");
                await LogRegistrationEventAsync(null, RegistrationAuditAction.LoginFailed, AuditOutcome.Failed, userNameOrEmail, "RATE_LIMITED", null, cancellationToken, processId);
                throw new UnauthorizedAccessException("Invalid credentials");
            }

            // Get user with password hash
            var (user, hashedPassword) = await _userRepository.GetByUserNameOrEmailWithPasswordHashAsync(
                userNameOrEmail, cancellationToken);

            if (user == null || string.IsNullOrWhiteSpace(hashedPassword))
            {
                _logger.LogWarning("Login failed: invalid credentials.");
                await LogAuditAsync(Guid.Empty, "USER_LOGIN_FAILED", "User", null,
                    "Invalid credentials", cancellationToken, userNameOrEmail, processId);
                throw new UnauthorizedAccessException("Invalid credentials");
            }

            // Verify password
            var verifyResult = _passwordHasher.VerifyHashedPassword(user, hashedPassword, password);
            if (verifyResult == PasswordVerificationResult.Failed)
            {
                _logger.LogWarning("Login failed: invalid password for user '{UserId}'", user.Id);
                await LogAuditAsync(user.Id, "USER_LOGIN_FAILED", "User", user.Id,
                    "Invalid password", cancellationToken, processId: processId);
                throw new UnauthorizedAccessException("Invalid credentials");
            }

            if (user.Status == UserStatus.Blocked)
            {
                await LogAuditAsync(user.Id, "USER_LOGIN_FAILED", "User", user.Id,
                    "User account is blocked", cancellationToken, processId: processId);
                throw new UserAccountBlockedException(user.BlockedUntilUtc);
            }

            // Do not disclose other inactive account states.
            if (user.Status != UserStatus.Active)
            {
                _logger.LogWarning("Login failed: user '{UserId}' is not active", user.Id);
                await LogAuditAsync(user.Id, "USER_LOGIN_FAILED", "User", user.Id,
                    "User account is not active", cancellationToken, processId: processId);
                throw new UnauthorizedAccessException("Invalid credentials");
            }

            await _redisSessionService.ResetCounterAsync(identityCounterKey, cancellationToken);
            await _redisSessionService.ResetCounterAsync(ipCounterKey, cancellationToken);

            // Check 2FA status
            if (user.TwoFactorEnabled && !string.IsNullOrWhiteSpace(user.TwoFactorSecret))
            {
                // 2FA is enabled for this user - require verification
                var sessionId = processId.ToString();

                _logger.LogInformation("Login STEP 1 - 2FA enabled for user '{UserId}'", user.Id);

                // 🔐 SECURITY: Decrypt secret from DB, store in Redis (NOT JWT!)
                var decryptedSecret = _encryptionService.Decrypt(user.TwoFactorSecret);

                // Store decrypted secret in Redis for verification (NOT in JWT!)
                await _redisSessionService.CreateSessionAsync(
                    sessionId,
                    user.Id.ToString(),
                    decryptedSecret,
                    SessionTimeoutSeconds,
                    cancellationToken);

                _logger.LogInformation(
                    "Login STEP 1: Created Redis session {SessionId} for user '{UserId}' (TOTP secret stored in Redis, NOT JWT)",
                    sessionId, user.Id);

                // Generate temp token (5 min) - with sessionId only, NO secret!
                var tempToken = _jwtTokenGenerator.GenerateToken(
                    user,
                    isTempToken: true,
                    context: new TokenContext
                    {
                        SessionId = sessionId,
                        TwoFactorRequired = true,
                        TotpSecret = string.Empty, // ✅ EMPTY - secret is in Redis!
                        BackupCodes = new List<string>()
                    });

                _logger.LogInformation("Login STEP 1 successful for user '{UserId}' - awaiting 2FA", user.Id);
                await LogAuditAsync(user.Id, "USER_LOGIN_STEP1_SUCCESS", "User", user.Id,
                    "User credentials verified and 2FA required", cancellationToken, processId: processId);

                return new UserLoginInitialResponse(
                    Token: tempToken,
                    SessionId: sessionId,
                    RequiresTwoFactor: true,
                    Username: user.UserName);
            }
            else
            {
                // 2FA not enabled - generate final token immediately
                var finalToken = _jwtTokenGenerator.GenerateToken(user, isTempToken: false);

                _logger.LogInformation("Login successful for user '{UserId}' without 2FA", user.Id);
                await LogAuditAsync(user.Id, "USER_LOGIN_SUCCESS", "User", user.Id,
                    "User logged in without 2FA", cancellationToken, processId: processId);

                return new UserLoginInitialResponse(
                    Token: finalToken,
                    SessionId: Guid.NewGuid().ToString(), // Not used when 2FA disabled
                    RequiresTwoFactor: false,
                    Username: user.UserName);
            }
        }
        catch (UnauthorizedAccessException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.LoginFailed,
                AuditOutcome.Failed, userNameOrEmail, "LOGIN_ERROR", null,
                cancellationToken, processId);
            _logger.LogError(ex, "Login error for user '{UserNameOrEmail}'", userNameOrEmail);
            throw new InvalidOperationException("Login failed", ex);
        }
    }

    /// <summary>
    /// LOGIN STEP 2:
    /// User provides 2FA code from authenticator
    /// Only called if user has 2FA enabled
    /// - Verifies code against encrypted TOTP secret
    /// - Returns final JWT token (60 min)
    /// </summary>
    public async Task<UserAuthCompleteResponse> VerifyUserTwoFactorAsync(
        string sessionId,
        string code,
        CancellationToken cancellationToken = default)
    {
        var processId = Guid.TryParse(sessionId, out var parsedProcessId)
            ? parsedProcessId
            : Guid.NewGuid();
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.TwoFactorVerificationFailed,
                AuditOutcome.Failed, null, "SESSION_ID_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Session ID is required", nameof(sessionId));
        }
        if (string.IsNullOrWhiteSpace(code))
        {
            await LogRegistrationEventAsync(null, RegistrationAuditAction.TwoFactorVerificationFailed,
                AuditOutcome.Failed, null, "CODE_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Code is required", nameof(code));
        }

        var delegated = false;
        try
        {
            // 🔑 1. Pobierz HttpContext
            var httpContext = _httpContextAccessor.HttpContext;
            if (httpContext == null)
                throw new UnauthorizedAccessException("No HTTP context");

            // 🔑 2. Pobierz userId z claims (JUŻ ZWERYFIKOWANY przez [Authorize])
            var userIdClaim = httpContext.User.FindFirst("userId")?.Value;

            if (!Guid.TryParse(userIdClaim, out var userId))
            {
                delegated = true;
                await LogRegistrationEventAsync(null, RegistrationAuditAction.TwoFactorVerificationFailed,
                    AuditOutcome.Failed, null, "INVALID_USER_CLAIM", null, cancellationToken, processId);
                throw new UnauthorizedAccessException("Invalid userId in token");
            }

            // 🔑 3. Wywołaj właściwą logikę (Redis + weryfikacja)
            delegated = true;
            return await VerifyUserTwoFactorInternalAsync(
                userId,
                code,
                sessionId,
                cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            if (!delegated)
            {
                await LogRegistrationEventAsync(null, RegistrationAuditAction.TwoFactorVerificationFailed,
                    AuditOutcome.Failed, null, "TWO_FACTOR_REJECTED", null, cancellationToken, processId);
            }
            throw;
        }
        catch (Exception ex)
        {
            if (!delegated)
            {
                await LogRegistrationEventAsync(null, RegistrationAuditAction.TwoFactorVerificationFailed,
                    AuditOutcome.Failed, null, "TWO_FACTOR_ERROR", null, cancellationToken, processId);
            }
            _logger.LogError(ex, "2FA verification error for session '{SessionId}'", sessionId);
            throw new InvalidOperationException("2FA verification failed 2", ex);
        }
    }

    /// <summary>
    /// LOGIN STEP 2 (Complete - with Redis session lookup + rate limiting)
    /// This is called from controller after JWT token validation
    /// 
    /// Flow:
    /// 1. Retrieve TOTP secret from Redis using sessionId
    /// 2. Check rate limiting (max 5 attempts, then lockout)
    /// 3. Verify 2FA code
    /// 4. If valid: issue final token + delete Redis session
    /// 5. If invalid: increment attempts + possibly lock
    /// </summary>
    public async Task<UserAuthCompleteResponse> VerifyUserTwoFactorInternalAsync(
        Guid userId,
        string code,
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        var processId = Guid.TryParse(sessionId, out var parsedProcessId)
            ? parsedProcessId
            : Guid.NewGuid();
        var outcomeLogged = false;
        await LogRegistrationEventAsync(userId, RegistrationAuditAction.TwoFactorVerificationStarted,
            AuditOutcome.Started, null, null, null, cancellationToken, processId);

        if (string.IsNullOrWhiteSpace(sessionId))
        {
            outcomeLogged = true;
            await LogRegistrationEventAsync(userId, RegistrationAuditAction.TwoFactorVerificationFailed,
                AuditOutcome.Failed, null, "SESSION_ID_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Session ID is required", nameof(sessionId));
        }
        if (string.IsNullOrWhiteSpace(code))
        {
            outcomeLogged = true;
            await LogRegistrationEventAsync(userId, RegistrationAuditAction.TwoFactorVerificationFailed,
                AuditOutcome.Failed, null, "CODE_REQUIRED", null, cancellationToken, processId);
            throw new ArgumentException("Code is required", nameof(code));
        }

        try
        {
            _logger.LogInformation(
                "Login STEP 2: Verifying 2FA code for user '{UserId}', sessionId={SessionId}",
                userId, sessionId);

            // 🔐 SECURITY: Get TOTP secret from Redis (NOT from JWT!)
            var sessionData = await _redisSessionService.GetSessionAsync(sessionId, cancellationToken);
            if (sessionData == null)
            {
                _logger.LogWarning(
                    "Login STEP 2: Session {SessionId} not found or expired for user '{UserId}'",
                    sessionId, userId);
                await LogAuditAsync(userId, "USER_2FA_VERIFY_FAILED", "User", userId,
                    "Session expired or missing during 2FA verification", cancellationToken,
                    processId: processId);
                outcomeLogged = true;
                throw new UnauthorizedAccessException("Session expired. Please login again.");
            }

            if (!Guid.TryParse(sessionData.UserId, out var sessionUserId) || sessionUserId != userId)
                throw new UnauthorizedAccessException("2FA session does not match the authenticated user.");

            var totpSecret = sessionData.TotpSecret;

            // Check rate limiting - is session locked?
            var isLocked = await _redisSessionService.IsSessionLockedAsync(sessionId, cancellationToken);
            if (isLocked)
            {
                _logger.LogWarning(
                    "Login STEP 2: Session {SessionId} is locked (too many failed attempts)",
                    sessionId);
                await LogAuditAsync(userId, "USER_2FA_VERIFY_FAILED", "User", userId,
                    "2FA session is locked", cancellationToken,
                    processId: processId);
                outcomeLogged = true;
                throw new InvalidOperationException(
                    "Too many failed attempts. Please try again in 5 minutes or login again.");
            }

            // Get current attempt count
            var attemptCount = await _redisSessionService.GetFailedAttemptsAsync(sessionId, cancellationToken);
            if (attemptCount >= MaxFailedAttempts)
            {
                // Lock session for 5 minutes
                await _redisSessionService.LockSessionAsync(sessionId, LockoutDurationSeconds, cancellationToken);
                _logger.LogWarning(
                    "Login STEP 2: Locked session {SessionId} after {Attempts} failed attempts",
                    sessionId, attemptCount);
                await LogAuditAsync(userId, "USER_2FA_VERIFY_FAILED", "User", userId,
                    "2FA attempt limit exceeded", cancellationToken,
                    processId: processId);
                outcomeLogged = true;
                throw new InvalidOperationException("Too many failed attempts. Please try again in 5 minutes.");
            }

            // Get user from database
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (user == null)
            {
                _logger.LogWarning("Login STEP 2: User '{UserId}' not found", userId);
                await LogAuditAsync(userId, "USER_2FA_VERIFY_FAILED", "User", userId,
                    "User not found during 2FA verification", cancellationToken,
                    processId: processId);
                outcomeLogged = true;
                throw new UnauthorizedAccessException("User not found");
            }

            if (user.Status != UserStatus.Active
                || !user.TwoFactorEnabled
                || string.IsNullOrWhiteSpace(user.TwoFactorSecret))
                throw new UnauthorizedAccessException("Two-factor authentication is not enabled for this account.");

            var isCodeValid = _twoFactorService.VerifyCode(totpSecret, code);
            if (!isCodeValid && !string.IsNullOrWhiteSpace(user.BackupCodes))
            {
                var hashedCodes = string.IsNullOrWhiteSpace(user.BackupCodes)
                    ? []
                    : JsonSerializer.Deserialize<string[]>(user.BackupCodes) ?? [];
                var (isBackupCodeValid, matchedIndex) = _twoFactorService.VerifyBackupCode(code, hashedCodes);
                if (isBackupCodeValid && matchedIndex.HasValue)
                {
                    var remainingCodes = SerializeBackupCodes(
                        hashedCodes.Where((_, index) => index != matchedIndex.Value));
                    isCodeValid = await _userRepository.TryUpdateTwoFactorAsync(
                        userId,
                        user.TwoFactorSecret,
                        user.BackupCodes,
                        user.TwoFactorSecret,
                        remainingCodes,
                        cancellationToken);

                    if (isCodeValid)
                    {
                        await LogRegistrationEventAsync(userId, RegistrationAuditAction.BackupCodeUsed,
                            AuditOutcome.Succeeded, user.Email, null, null, cancellationToken, processId);
                    }
                }
            }

            if (!isCodeValid)
            {
                // Increment attempt counter
                var newAttemptCount = await _redisSessionService.IncrementFailedAttemptsAsync(sessionId, cancellationToken);
                _logger.LogWarning(
                    "Login STEP 2: Invalid 2FA code for user '{UserId}', session {SessionId} - " +
                    "attempt {AttemptNumber} of {MaxAttempts}",
                    userId, sessionId, newAttemptCount, MaxFailedAttempts);
                await LogAuditAsync(userId, "USER_2FA_VERIFY_FAILED", "User", userId,
                    $"Invalid 2FA code attempt {newAttemptCount}/{MaxFailedAttempts}", cancellationToken,
                    processId: processId);
                outcomeLogged = true;

                if (newAttemptCount >= MaxFailedAttempts)
                {
                    await _redisSessionService.LockSessionAsync(sessionId, LockoutDurationSeconds, cancellationToken);
                    throw new UnauthorizedAccessException(
                        $"Invalid 2FA code (attempt {newAttemptCount}/{MaxFailedAttempts}). " +
                        "Account locked for 5 minutes.");
                }

                throw new UnauthorizedAccessException(
                    $"Invalid 2FA code (attempt {newAttemptCount}/{MaxFailedAttempts})");
            }

            _logger.LogInformation(
                "Login STEP 2: 2FA code verified for user '{UserId}' - issuing final token",
                userId);

            // ✅ Code is valid! Generate final token

            // 🔐 CLEANUP: Delete session from Redis (successful verification)
            await _redisSessionService.DeleteSessionAsync(sessionId, cancellationToken);
            _logger.LogInformation("Cleaned up Redis session {SessionId}", sessionId);

            // 🔐 UPDATE LAST LOGIN (user successfully logged in)
            await _userRepository.UpdateLastLoginAsync(user.Id, DateTimeOffset.UtcNow, cancellationToken);

            // Generate final JWT token (60 min)
            var finalToken = _jwtTokenGenerator.GenerateToken(user, isTempToken: false);
            var expiresAt = DateTimeOffset.UtcNow.AddMinutes(60).ToUnixTimeSeconds();

            await LogAuditAsync(userId, "USER_2FA_VERIFY_SUCCESS", "User", userId,
                "User successfully verified 2FA and logged in", cancellationToken,
                processId: processId);
            outcomeLogged = true;
            _logger.LogInformation("User '{UserId}' authenticated with 2FA", userId);

            return new UserAuthCompleteResponse(
                Token: finalToken,
                UserId: user.Id,
                Username: user.UserName,
                ExpiresAt: expiresAt,
                Role: user.Role.ToString());
        }
        catch (UnauthorizedAccessException)
        {
            if (!outcomeLogged)
            {
                await LogRegistrationEventAsync(userId, RegistrationAuditAction.TwoFactorVerificationFailed,
                    AuditOutcome.Failed, null, "TWO_FACTOR_REJECTED", null, cancellationToken, processId);
            }
            throw;
        }
        catch (Exception ex)
        {
            if (!outcomeLogged)
            {
                await LogRegistrationEventAsync(userId, RegistrationAuditAction.TwoFactorVerificationFailed,
                    AuditOutcome.Failed, null, "TWO_FACTOR_ERROR", null, cancellationToken, processId);
            }
            // 🔐 CLEANUP: Delete session from Redis on error
            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                try
                {
                    await _redisSessionService.DeleteSessionAsync(sessionId, cancellationToken);
                }
                catch (Exception cleanupEx)
                {
                    _logger.LogError(cleanupEx, "Error cleaning up Redis session {SessionId}", sessionId);
                }
            }

            _logger.LogError(ex, "Login STEP 2 error for user '{UserId}'", userId);
            throw new InvalidOperationException("2FA verification failed", ex);
        }
    }

    public async Task<bool> UserLogoutAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        await LogAuditAsync(userId, "USER_LOGOUT_SUCCESS", "User", userId,
            "User logged out successfully", cancellationToken,
            processId: Guid.NewGuid());

        _logger.LogInformation("User {UserId} logged out", userId);
        return true;
    }

    /// <summary>
    /// Begin replacing the authenticator for an already protected account.
    /// The current factor remains valid until the new authenticator is confirmed.
    /// </summary>
    public async Task<UserTwoFactorSetupResponse> Setup2FAGenerateAsync(
        Guid userId,
        string currentCode,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(currentCode))
            throw new ArgumentException("Current 2FA code is required.", nameof(currentCode));

        var user = await _userRepository.GetByIdAsync(userId, cancellationToken)
            ?? throw new UnauthorizedAccessException("User not found.");
        if (user.Role != UserRole.User || user.Status != UserStatus.Active)
            throw new UnauthorizedAccessException("An active user account is required.");
        if (!user.TwoFactorEnabled || string.IsNullOrWhiteSpace(user.TwoFactorSecret))
            throw new InvalidOperationException("Two-factor authentication is not enabled.");

        var lockKey = $"user-2fa-manage:{userId:N}";
        if (await _redisSessionService.IsSessionLockedAsync(lockKey, cancellationToken))
            throw new UnauthorizedAccessException("Too many invalid 2FA attempts. Try again later.");

        var hashedCodes = string.IsNullOrWhiteSpace(user.BackupCodes)
            ? Array.Empty<string>()
            : JsonSerializer.Deserialize<string[]>(user.BackupCodes) ?? [];
        var decryptedSecret = _encryptionService.Decrypt(user.TwoFactorSecret);
        var isTotpValid = _twoFactorService.VerifyCode(decryptedSecret, currentCode);
        var matchedBackupIndex = (int?)null;

        if (!isTotpValid)
        {
            var backupMatch = _twoFactorService.VerifyBackupCode(currentCode, hashedCodes);
            if (backupMatch.IsValid)
                matchedBackupIndex = backupMatch.MatchedIndex;
        }

        if (!isTotpValid && !matchedBackupIndex.HasValue)
        {
            var attempts = await _redisSessionService.IncrementFailedAttemptsAsync(lockKey, cancellationToken);
            if (attempts >= MaxFailedAttempts)
                await _redisSessionService.LockSessionAsync(lockKey, LockoutDurationSeconds, cancellationToken);
            await LogRegistrationEventAsync(userId, RegistrationAuditAction.TwoFactorVerificationFailed,
                AuditOutcome.Failed, user.Email, "AUTHENTICATOR_REPLACEMENT_REAUTH_FAILED", null,
                cancellationToken);
            throw new UnauthorizedAccessException("Invalid 2FA code.");
        }

        var expectedBackupCodes = user.BackupCodes;
        if (matchedBackupIndex.HasValue)
        {
            expectedBackupCodes = SerializeBackupCodes(
                hashedCodes.Where((_, index) => index != matchedBackupIndex.Value));
        }

        var secret = _twoFactorService.GenerateSecret();
        var sessionId = $"user-2fa-replace:{Guid.NewGuid():N}";
        var pendingSession = new AuthenticatorReplacementSession(
            secret.Secret,
            user.TwoFactorSecret,
            expectedBackupCodes);

        if (!await _redisSessionService.CreateSessionAsync(
                sessionId,
                userId.ToString(),
                JsonSerializer.Serialize(pendingSession),
                SessionTimeoutSeconds,
                ct: cancellationToken))
            throw new InvalidOperationException("Could not start authenticator replacement.");

        if (matchedBackupIndex.HasValue)
        {
            var consumed = await _userRepository.TryUpdateTwoFactorAsync(
                userId,
                user.TwoFactorSecret,
                user.BackupCodes,
                user.TwoFactorSecret,
                expectedBackupCodes,
                cancellationToken);
            if (!consumed)
            {
                await _redisSessionService.DeleteSessionAsync(sessionId, cancellationToken);
                throw new UnauthorizedAccessException("The recovery code has already been used.");
            }

            await LogRegistrationEventAsync(userId, RegistrationAuditAction.BackupCodeUsed,
                AuditOutcome.Succeeded, user.Email, null, null, cancellationToken);
        }

        await _redisSessionService.DeleteSessionAsync(lockKey, cancellationToken);
        await LogRegistrationEventAsync(userId, RegistrationAuditAction.TwoFactorSetupStarted,
            AuditOutcome.Started, user.Email, null, new { Operation = "AuthenticatorReplacement" },
            cancellationToken);

        return new UserTwoFactorSetupResponse(
            QrCodeDataUrl: secret.QrCodeDataUrl,
            ManualKey: secret.Secret,
            SessionId: sessionId);
    }

    /// <summary>
    /// Confirm the new authenticator and atomically replace its secret and recovery codes.
    /// </summary>
    public async Task<UserTwoFactorEnableResponse> Setup2FAEnableAsync(
        Guid userId,
        string sessionId,
        string code,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            throw new ArgumentException("Session ID is required", nameof(sessionId));
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("Code is required", nameof(code));

        var pendingSession = await _redisSessionService.GetSessionAsync(sessionId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Authenticator setup expired. Start again.");
        if (!Guid.TryParse(pendingSession.UserId, out var sessionUserId) || sessionUserId != userId)
            throw new UnauthorizedAccessException("Authenticator setup does not belong to this user.");

        var pending = JsonSerializer.Deserialize<AuthenticatorReplacementSession>(pendingSession.TotpSecret)
            ?? throw new InvalidOperationException("Authenticator setup data is invalid.");

        if (await _redisSessionService.IsSessionLockedAsync(sessionId, cancellationToken))
            throw new UnauthorizedAccessException("Too many invalid codes. Start the setup again later.");

        if (!_twoFactorService.VerifyCode(pending.NewSecret, code))
        {
            var attempts = await _redisSessionService.IncrementFailedAttemptsAsync(sessionId, cancellationToken);
            if (attempts >= MaxFailedAttempts)
                await _redisSessionService.LockSessionAsync(sessionId, LockoutDurationSeconds, cancellationToken);

            await LogRegistrationEventAsync(userId, RegistrationAuditAction.TwoFactorVerificationFailed,
                AuditOutcome.Failed, null, "NEW_AUTHENTICATOR_CODE_INVALID", null, cancellationToken);
            throw new UnauthorizedAccessException("The code from the new authenticator is invalid.");
        }

        var backupCodes = _twoFactorService.GenerateBackupCodes();
        var backupCodesJson = SerializeBackupCodes(
            backupCodes.Select(_twoFactorService.HashBackupCode));
        var encryptedSecret = _encryptionService.Encrypt(pending.NewSecret);

        var updated = await _userRepository.TryUpdateTwoFactorAsync(
            userId,
            pending.ExpectedEncryptedSecret,
            pending.ExpectedBackupCodes,
            encryptedSecret,
            backupCodesJson,
            cancellationToken);
        if (!updated)
        {
            await _redisSessionService.DeleteSessionAsync(sessionId, cancellationToken);
            throw new InvalidOperationException("2FA settings changed during setup. Start again.");
        }

        await _redisSessionService.DeleteSessionAsync(sessionId, cancellationToken);
        await LogRegistrationEventAsync(userId, RegistrationAuditAction.TwoFactorSetupCompleted,
            AuditOutcome.Succeeded, null, null, new { Operation = "AuthenticatorReplaced" },
            cancellationToken);

        return new UserTwoFactorEnableResponse(
            BackupCodes: backupCodes.ToList(),
            Message: "Authenticator został wymieniony. Poprzednie kody zapasowe są nieważne; zapisz nowe kody.");
    }

    /// <summary>
    /// OPTIONAL: User disables 2FA on their account
    /// Requires current 2FA code as security verification
    /// </summary>
    public Task<UserTwoFactorDisableResponse> DisableTwoFactorAsync(
        Guid userId,
        string code,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
            return Task.FromException<UserTwoFactorDisableResponse>(
                new ArgumentException("Code is required", nameof(code)));

        return Task.FromException<UserTwoFactorDisableResponse>(
            new NotSupportedException("Disabling user 2FA is not supported."));
    }

    /// <summary>
    /// Check 2FA status for user
    /// Returns whether 2FA is enabled and number of backup codes remaining
    /// </summary>
    public async Task<UserTwoFactorStatusResponse> Get2FAStatusAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (user == null)
                throw new UnauthorizedAccessException("User not found");

            int? backupCodesCount = null;
            if (user.TwoFactorEnabled && !string.IsNullOrWhiteSpace(user.BackupCodes))
            {
                var codes = JsonSerializer.Deserialize<string[]>(user.BackupCodes) ?? [];
                backupCodesCount = codes.Length;
            }

            _logger.LogInformation("2FA status check for user '{UserId}': 2FA enabled={TwoFactorEnabled}, backup codes={BackupCodesCount}",
                userId, user.TwoFactorEnabled, backupCodesCount);

            return new UserTwoFactorStatusResponse(
                TwoFactorEnabled: user.TwoFactorEnabled,
                RemainingBackupCodes: backupCodesCount);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "2FA status check error for user '{UserId}'", userId);
            throw new InvalidOperationException("Failed to get 2FA status", ex);
        }
    }

    public async Task<List<string>> RegenerateBackupCodesAsync(
        Guid userId,
        string code,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("Current 2FA code is required.", nameof(code));

        var user = await _userRepository.GetByIdAsync(userId, cancellationToken)
            ?? throw new UnauthorizedAccessException("User not found.");
        if (user.Role != UserRole.User || user.Status != UserStatus.Active
            || !user.TwoFactorEnabled || string.IsNullOrWhiteSpace(user.TwoFactorSecret))
            throw new InvalidOperationException("Two-factor authentication is not enabled.");

        var lockKey = $"user-2fa-manage:{userId:N}";
        if (await _redisSessionService.IsSessionLockedAsync(lockKey, cancellationToken))
            throw new UnauthorizedAccessException("Too many invalid 2FA attempts. Try again later.");

        var hashes = string.IsNullOrWhiteSpace(user.BackupCodes)
            ? Array.Empty<string>()
            : JsonSerializer.Deserialize<string[]>(user.BackupCodes) ?? [];
        var decryptedSecret = _encryptionService.Decrypt(user.TwoFactorSecret);
        var isValid = _twoFactorService.VerifyCode(decryptedSecret, code);
        if (!isValid)
        {
            var backupMatch = _twoFactorService.VerifyBackupCode(code, hashes);
            isValid = backupMatch.IsValid && backupMatch.MatchedIndex.HasValue;
        }

        if (!isValid)
        {
            var attempts = await _redisSessionService.IncrementFailedAttemptsAsync(lockKey, cancellationToken);
            if (attempts >= MaxFailedAttempts)
                await _redisSessionService.LockSessionAsync(lockKey, LockoutDurationSeconds, cancellationToken);
            await LogRegistrationEventAsync(userId, RegistrationAuditAction.TwoFactorVerificationFailed,
                AuditOutcome.Failed, user.Email, "BACKUP_CODE_ROTATION_REAUTH_FAILED", null,
                cancellationToken);
            throw new UnauthorizedAccessException("Invalid 2FA code.");
        }

        var backupCodes = _twoFactorService.GenerateBackupCodes();
        var newBackupCodesJson = SerializeBackupCodes(
            backupCodes.Select(_twoFactorService.HashBackupCode));
        var updated = await _userRepository.TryUpdateTwoFactorAsync(
            userId,
            user.TwoFactorSecret,
            user.BackupCodes,
            user.TwoFactorSecret,
            newBackupCodesJson,
            cancellationToken);
        if (!updated)
            throw new InvalidOperationException("2FA settings changed. Please retry the operation.");

        await _redisSessionService.DeleteSessionAsync(lockKey, cancellationToken);
        await LogRegistrationEventAsync(userId, RegistrationAuditAction.BackupCodesRegenerated,
            AuditOutcome.Succeeded, user.Email, null, null, cancellationToken);
        return backupCodes.ToList();
    }

    private static string SerializeBackupCodes(IEnumerable<string> backupCodes)
        => JsonSerializer.Serialize(backupCodes);

    private sealed record AuthenticatorReplacementSession(
        string NewSecret,
        string ExpectedEncryptedSecret,
        string ExpectedBackupCodes);

    /// <summary>
    /// Validate JWT token and extract all claims
    /// Used by controller to extract user data from temp tokens
    /// </summary>
    public Dictionary<string, string>? ValidateTokenAndExtractClaims(string token)
    {
        try
        {
            return _jwtTokenGenerator.ValidateTokenAndGetClaims(token);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Token validation failed");
            return null;
        }
    }

    /// <summary>
    /// Get Redis session data for user registration
    /// Retrieves registration data stored in Redis during Step 1
    /// </summary>
    public async Task<TwoFASessionData?> GetRedisSessionDataAsync(
        string sessionId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            throw new ArgumentException("Session ID is required", nameof(sessionId));

        return await _redisSessionService.GetSessionAsync(sessionId, cancellationToken);
    }
}
