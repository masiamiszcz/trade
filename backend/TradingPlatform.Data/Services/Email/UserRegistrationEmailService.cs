using System.Globalization;
using System.Net;
using Microsoft.Extensions.Options;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Data.Services.Email;

public sealed class UserRegistrationEmailService : IUserRegistrationEmailService
{
    private readonly IEmailSender _emailSender;
    private readonly FrontendUrlOptions _frontendOptions;

    public UserRegistrationEmailService(
        IEmailSender emailSender,
        IOptions<FrontendUrlOptions> frontendOptions)
    {
        _emailSender = emailSender ?? throw new ArgumentNullException(nameof(emailSender));
        _frontendOptions = frontendOptions?.Value ?? throw new ArgumentNullException(nameof(frontendOptions));
    }

    public Task SendConfirmationAsync(
        string email,
        string firstName,
        string token,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(firstName);
        ArgumentException.ThrowIfNullOrWhiteSpace(token);

        var confirmationUrl = FrontendUrlBuilder.BuildWithFragment(
            _frontendOptions.BaseUrl,
            "/register/verify-email",
            "token",
            token);
        var safeFirstName = WebUtility.HtmlEncode(firstName);
        var safeConfirmationUrl = WebUtility.HtmlEncode(confirmationUrl);
        var expiration = expiresAtUtc.ToUniversalTime().ToString(
            "yyyy-MM-dd HH:mm 'UTC'",
            CultureInfo.InvariantCulture);

        return _emailSender.SendAsync(
            new EmailMessage(
                email,
                "Potwierdź adres e-mail - Trading Platform",
                $"Cześć {firstName},\n\n" +
                "Aby kontynuować rejestrację w Trading Platform, otwórz poniższy link:\n" +
                $"{confirmationUrl}\n\n" +
                $"Link wygaśnie: {expiration}.\n" +
                "Jeśli nie rejestrowałeś(-aś) konta, zignoruj tę wiadomość.",
                $"""
                <p>Cześć {safeFirstName},</p>
                <p>Aby kontynuować rejestrację w Trading Platform, potwierdź swój adres e-mail:</p>
                <p><a href="{safeConfirmationUrl}">Potwierdź adres e-mail</a></p>
                <p>Link wygaśnie: {WebUtility.HtmlEncode(expiration)}.</p>
                <p>Jeśli nie rejestrowałeś(-aś) konta, zignoruj tę wiadomość.</p>
                """),
            cancellationToken);
    }
}
