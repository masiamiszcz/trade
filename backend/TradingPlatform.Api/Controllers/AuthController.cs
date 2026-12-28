using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TradingPlatform.Core.Exceptions;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Api.Controllers;

/// <summary>
/// Request DTOs for User Authentication
/// </summary>
public sealed record UserRegisterInitialRequest(
    string Username,
    string Email,
    string FirstName,
    string LastName,
    string Password,
    string BaseCurrency);

public sealed record UserRegisterComplete2FARequest(
    string SessionId,
    string Code);

public sealed record UserRegisterVerifyEmailRequest(string Token);

public sealed record UserRegisterResendEmailRequest(Guid RegistrationId);

public sealed record UserLoginInitialRequest(
    string UserNameOrEmail,
    string Password);

public sealed record UserVerifyLogin2FARequest(
    string SessionId,
    string Code);

public sealed record UserSetup2FAInitialRequest(string Code);

public sealed record UserSetup2FAEnableRequest(
    string SessionId,
    string Code);

public sealed record UserDisable2FARequest(
    string Code);

public sealed record UserRegenerateBackupCodesRequest(string Code);

/// <summary>
/// User Authentication Controller
/// Handles mandatory 2FA during registration and optional 2FA during login
/// 
/// Registration flow:
/// 1. POST /register - Validate details and send an email confirmation link
/// 2. POST /register/verify-email - Confirm email and return a temporary 2FA session
/// 3. POST /register/verify-2fa - Verify 2FA, create user and return final token
/// </summary>
[ApiController]
[Route("api/user")]
public sealed class UserAuthController : ControllerBase
{
    private readonly IUserAuthService _userAuthService;
    private readonly IRedisSessionService _redisSessionService;

    public UserAuthController(
        IUserAuthService userAuthService,
        IRedisSessionService redisSessionService)
    {
        _userAuthService = userAuthService;
        _redisSessionService = redisSessionService;
    }

    /// <summary>Validate the registration form and send an email confirmation link.</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    public async Task<IActionResult> RegisterInitial([FromBody] UserRegisterInitialRequest request, CancellationToken cancellationToken)
    {
        var response = await _userAuthService.RegisterInitialAsync(
            request.Username,
            request.Email,
            request.FirstName,
            request.LastName,
            request.Password,
            request.BaseCurrency,
            cancellationToken);
        return Ok(response);
    }

    [HttpPost("register/verify-email")]
    [AllowAnonymous]
    public async Task<IActionResult> VerifyRegistrationEmail(
        [FromBody] UserRegisterVerifyEmailRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await _userAuthService.ConfirmRegistrationEmailAsync(
                request.Token,
                cancellationToken);
            return Ok(response);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    [HttpPost("register/resend-email")]
    [AllowAnonymous]
    public async Task<IActionResult> ResendRegistrationEmail(
        [FromBody] UserRegisterResendEmailRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await _userAuthService.ResendRegistrationConfirmationAsync(
                request.RegistrationId,
                cancellationToken);
            return Ok(response);
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status410Gone, new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Step 2 of user registration: Verify 2FA code and create user account
    /// 
    /// Security flow:
    /// 1. Frontend sends temp token (from Step 1) in Authorization header
    /// 2. Token contains: userId, sessionId, requires_2fa claim
    /// 3. Backend extracts sessionId from token claims
    /// 4. Backend retrieves TOTP secret from Redis using sessionId
    /// 5. Backend verifies 2FA code against Redis-stored secret
    /// 6. Backend creates user account + deletes Redis session
    /// 
    /// ✅ TOTP secret NEVER in JWT - stored in Redis instead!
    /// </summary>
    [HttpPost("register/verify-2fa")]
    [AllowAnonymous]
    public async Task<IActionResult> RegisterComplete2FA([FromBody] UserRegisterComplete2FARequest request, CancellationToken cancellationToken)
    {
        try
        {
            // Extract Bearer token from Authorization header
            var authHeader = Request.Headers["Authorization"].FirstOrDefault();
            if (string.IsNullOrEmpty(authHeader) || !authHeader.StartsWith("Bearer "))
                return Unauthorized(new { error = "Authorization token required" });

            var token = authHeader.Substring("Bearer ".Length).Trim();

            // Validate token and extract claims
            var claims = _userAuthService.ValidateTokenAndExtractClaims(token);
            if (claims == null)
                return Unauthorized(new { error = "Invalid or expired token" });

            // Extract userId from token
            if (!Guid.TryParse(claims.GetValueOrDefault("userId") ?? claims.GetValueOrDefault("sub"), out var userId))
                return BadRequest(new { error = "Invalid user ID in token" });

            // The token's session ID is authoritative; the body value is checked for consistency.
            var sessionId = claims.GetValueOrDefault("session_id");
            if (string.IsNullOrEmpty(sessionId))
                return BadRequest(new { error = "Session ID missing from token" });
            if (!string.Equals(request.SessionId, sessionId, StringComparison.Ordinal))
                return BadRequest(new { error = "Session ID does not match the registration session" });

            // 🔐 SECURITY: Extract user metadata from Redis session (NOT from JWT claims!)
            // This ensures frontend cannot modify registration data
            var registrationSession = await _userAuthService.GetRedisSessionDataAsync(sessionId, cancellationToken);
            if (registrationSession == null)
                return BadRequest(new { error = "Registration session not found - please start registration again" });

            // Parse registration data from Redis session
            using var registrationDocument = System.Text.Json.JsonDocument.Parse(registrationSession.TotpSecret);
            var registrationData = registrationDocument.RootElement;
            if (!registrationData.TryGetProperty("EmailConfirmed", out var emailConfirmed) ||
                !emailConfirmed.GetBoolean())
            {
                return Unauthorized(new { error = "Email confirmation is required before 2FA registration" });
            }
            var username = registrationData.GetProperty("Username").GetString() ?? "";
            var email = registrationData.GetProperty("Email").GetString() ?? "";
            var firstName = registrationData.GetProperty("FirstName").GetString() ?? "";
            var lastName = registrationData.GetProperty("LastName").GetString() ?? "";
            var baseCurrency = registrationData.GetProperty("BaseCurrency").GetString() ?? "PLN";

            if (string.IsNullOrEmpty(username))
                return BadRequest(new { error = "Username missing from registration data" });
            if (string.IsNullOrEmpty(email))
                return BadRequest(new { error = "Email missing from registration data" });

            // Call service with sessionId (service will retrieve secret, password, backup codes from Redis)
            var response = await _userAuthService.RegisterCompleteInternalAsync(
                userId,
                username,
                email,
                firstName,
                lastName,
                baseCurrency,
                request.Code,
                sessionId,  // ← Service fetches secret, password, backup codes, registration data from Redis using this
                cancellationToken);

            return Ok(response);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
        catch (Exception)
        {
            return StatusCode(500, new { error = "Registration verification failed" });
        }
    }

    /// <summary>
    /// Step 1 of user login: Authenticate and return token
    /// - If 2FA disabled: returns final token (user logged in)
    /// - If 2FA enabled: returns temporary token (requires step 2)
    /// </summary>
    [HttpPost("login")]
    [AllowAnonymous]
    public async Task<IActionResult> LoginInitial([FromBody] UserLoginInitialRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var response = await _userAuthService.LoginInitialAsync(
                request.UserNameOrEmail,
                request.Password,
                cancellationToken);
            return Ok(response);
        }
        catch (UserAccountBlockedException ex)
        {
            return StatusCode(403, new
            {
                code = "USER_BLOCKED",
                message = "Konto użytkownika jest zablokowane.",
                blockedUntilUtc = ex.BlockedUntilUtc,
                isPermanent = ex.IsPermanent
            });
        }
    }

    /// <summary>
    /// Logout current user
    /// POST /api/auth/logout
    /// </summary>
    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (User.HasClaim("requires_2fa", "true"))
            return Unauthorized(new { error = "Complete two-factor authentication before logging out." });

        var userIdClaim = User.FindFirst("userId")?.Value
            ?? User.FindFirst("sub")?.Value
            ?? User.FindFirst("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier")?.Value;

        if (!Guid.TryParse(userIdClaim, out var userId))
            return Unauthorized(new { error = "Invalid user token" });

        var tokenId = User.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
        var expiration = User.FindFirst(JwtRegisteredClaimNames.Exp)?.Value;
        if (!Guid.TryParse(tokenId, out _) || !long.TryParse(expiration, out var expiresAt))
            return Unauthorized(new { error = "Invalid user token" });

        await _redisSessionService.RevokeTokenAsync(
            tokenId!,
            DateTimeOffset.FromUnixTimeSeconds(expiresAt),
            cancellationToken);
        await _userAuthService.UserLogoutAsync(userId, cancellationToken);
        return Ok(new { success = true, message = "User logged out successfully" });
    }

    /// <summary>
    /// Step 2 of user login: Verify 2FA code (only required if user has 2FA enabled)
    /// Returns final token after successful 2FA verification
    /// Uses sessionId (from temp token) to retrieve TOTP secret from Redis
    /// 
    /// Security: MUST use [Authorize] because wrapper extracts userId from httpContext.User
    /// Frontend sends temp token in Authorization header - [Authorize] validates it
    /// </summary>
    [HttpPost("verify-2fa")]
    [Authorize]
    public async Task<IActionResult> VerifyLogin2FA([FromBody] UserVerifyLogin2FARequest request, CancellationToken cancellationToken)
    {
        try
        {
            // Extract Bearer token from Authorization header
            var authHeader = Request.Headers["Authorization"].FirstOrDefault();
            if (string.IsNullOrEmpty(authHeader) || !authHeader.StartsWith("Bearer "))
                return Unauthorized(new { error = "Authorization token required" });

            var token = authHeader.Substring("Bearer ".Length).Trim();

            // Validate token and extract claims
            var claims = _userAuthService.ValidateTokenAndExtractClaims(token);
            if (claims == null)
                return Unauthorized(new { error = "Invalid or expired token" });

            // Extract required data from claims
            if (!Guid.TryParse(claims.GetValueOrDefault("userId") ?? claims.GetValueOrDefault("sub"), out var userId))
                return BadRequest(new { error = "Invalid user ID in token" });

            // 🔐 SECURITY: Extract sessionId (pointer to Redis where TOTP secret is stored)
            var sessionId = claims.GetValueOrDefault("session_id");
            if (string.IsNullOrEmpty(sessionId))
                return BadRequest(new { error = "Session ID missing from token - must provide 2FA temp token" });

            // Call service with sessionId (service retrieves secret from Redis)
            var response = await _userAuthService.VerifyUserTwoFactorAsync(
                sessionId: sessionId,
                code: request.Code,
                cancellationToken: cancellationToken);

            return Ok(response);
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
        catch (Exception)
        {
            return StatusCode(500, new { error = "2FA verification failed" });
        }
    }

    /// <summary>
    /// Begin replacing the authenticator for an authenticated user.
    /// The current authenticator remains active until the new one is confirmed.
    /// </summary>
    [HttpPost("2fa-setup")]
    [Authorize]
    public async Task<IActionResult> Setup2FAInitial([FromBody] UserSetup2FAInitialRequest request, CancellationToken cancellationToken)
    {
        if (User.HasClaim("requires_2fa", "true"))
            return Unauthorized(new { error = "Complete login verification before changing 2FA settings." });

        var userIdClaim = User.FindFirst("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier")?.Value;
        if (string.IsNullOrEmpty(userIdClaim) || !Guid.TryParse(userIdClaim, out var userId))
            return Unauthorized("User ID not found in token");

        try
        {
            var response = await _userAuthService.Setup2FAGenerateAsync(userId, request.Code, cancellationToken);
            return Ok(response);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    /// <summary>
    /// Confirm the new authenticator after the user scans its QR code and verifies a TOTP code.
    /// </summary>
    [HttpPost("2fa-enable")]
    [Authorize]
    public async Task<IActionResult> Setup2FAEnable([FromBody] UserSetup2FAEnableRequest request, CancellationToken cancellationToken)
    {
        if (User.HasClaim("requires_2fa", "true"))
            return Unauthorized(new { error = "Complete login verification before changing 2FA settings." });

        var userIdClaim = User.FindFirst("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier")?.Value;
        if (string.IsNullOrEmpty(userIdClaim) || !Guid.TryParse(userIdClaim, out var userId))
            return Unauthorized("User ID not found in token");

        try
        {
            var response = await _userAuthService.Setup2FAEnableAsync(
                userId,
                request.SessionId,
                request.Code,
                cancellationToken);
            return Ok(response);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    [HttpPost("backup-codes/regenerate")]
    [Authorize]
    public async Task<IActionResult> RegenerateBackupCodes(
        [FromBody] UserRegenerateBackupCodesRequest request,
        CancellationToken cancellationToken)
    {
        if (User.HasClaim("requires_2fa", "true"))
            return Unauthorized(new { error = "Complete login verification before regenerating backup codes." });

        var userIdClaim = User.FindFirst("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier")?.Value;
        if (!Guid.TryParse(userIdClaim, out var userId))
            return Unauthorized("User ID not found in token");

        try
        {
            var codes = await _userAuthService.RegenerateBackupCodesAsync(userId, request.Code, cancellationToken);
            return Ok(new { backupCodes = codes, success = true, message = "Nowe kody zapasowe zostały wygenerowane. Zapisz je w bezpiecznym miejscu." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return Unauthorized(new { error = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new { error = ex.Message });
        }
    }

    /// <summary>Legacy endpoint; disabling 2FA is not supported.</summary>
    [HttpPost("2fa-disable")]
    [Authorize]
    public async Task<IActionResult> Disable2FA([FromBody] UserDisable2FARequest request, CancellationToken cancellationToken)
    {
        var userIdClaim = User.FindFirst("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier")?.Value;
        if (string.IsNullOrEmpty(userIdClaim) || !Guid.TryParse(userIdClaim, out var userId))
            return Unauthorized("User ID not found in token");

        var response = await _userAuthService.DisableTwoFactorAsync(userId, request.Code, cancellationToken);
        return Ok(response);
    }

    /// <summary>
    /// Get 2FA status for authenticated user
    /// </summary>
    [HttpGet("2fa-status")]
    [Authorize]
    public async Task<IActionResult> Get2FAStatus(CancellationToken cancellationToken)
    {
        if (User.HasClaim("requires_2fa", "true"))
            return Unauthorized(new { error = "Complete login verification before checking 2FA settings." });

        var userIdClaim = User.FindFirst("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/nameidentifier")?.Value;
        if (string.IsNullOrEmpty(userIdClaim) || !Guid.TryParse(userIdClaim, out var userId))
            return Unauthorized("User ID not found in token");

        var response = await _userAuthService.Get2FAStatusAsync(userId, cancellationToken);
        return Ok(response);
    }
}
