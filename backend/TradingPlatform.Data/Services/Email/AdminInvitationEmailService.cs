using System.Globalization;
using System.Net;
using Microsoft.Extensions.Options;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Data.Services.Email;

public sealed class AdminInvitationEmailService : IAdminInvitationEmailService
{
    private readonly IEmailSender _emailSender;
    private readonly FrontendUrlOptions _frontendOptions;

    public AdminInvitationEmailService(
        IEmailSender emailSender,
        IOptions<FrontendUrlOptions> frontendOptions)
    {
        _emailSender = emailSender;
        _frontendOptions = frontendOptions.Value;
    }

    public Task SendInvitationAsync(
        string email,
        string firstName,
        string invitationToken,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        ArgumentException.ThrowIfNullOrWhiteSpace(firstName);
        ArgumentException.ThrowIfNullOrWhiteSpace(invitationToken);

        var invitationUrl = FrontendUrlBuilder.Build(
            _frontendOptions.BaseUrl,
            "/admin/register",
            "token",
            invitationToken);
        var safeFirstName = WebUtility.HtmlEncode(firstName);
        var safeInvitationUrl = WebUtility.HtmlEncode(invitationUrl);
        var expiration = expiresAtUtc.ToUniversalTime().ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

        var emailMessage = new EmailMessage(
            email,
            "Zaproszenie do Trading Platform",
            $"Cześć {firstName},\n\n" +
            $"Otrzymujesz zaproszenie do panelu administratora Trading Platform.\n" +
            $"Dokończ rejestrację, otwierając link:\n{invitationUrl}\n\n" +
            $"Link wygaśnie: {expiration}.\n" +
            "Jeśli nie oczekujesz tego zaproszenia, zignoruj tę wiadomość.",
            $"""
            <p>Cześć {safeFirstName},</p>
            <p>Otrzymujesz zaproszenie do panelu administratora Trading Platform.</p>
            <p><a href="{safeInvitationUrl}">Dokończ rejestrację administratora</a></p>
            <p>Link wygaśnie: {WebUtility.HtmlEncode(expiration)}.</p>
            <p>Jeśli nie oczekujesz tego zaproszenia, zignoruj tę wiadomość.</p>
            """);

        return _emailSender.SendAsync(emailMessage, cancellationToken);
    }
}
