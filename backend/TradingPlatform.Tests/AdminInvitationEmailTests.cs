using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Microsoft.Extensions.Logging.Abstractions;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Services;
using TradingPlatform.Data.Entities;
using TradingPlatform.Data.Services.Email;

namespace TradingPlatform.Tests;

public sealed class AdminInvitationEmailTests
{
    [Fact]
    public async Task AdminInvitationEmailService_BuildsConfiguredEscapedLinkAndSafeMessage()
    {
        EmailMessage? sentEmail = null;
        var sender = new Mock<IEmailSender>();
        sender
            .Setup(service => service.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()))
            .Callback<EmailMessage, CancellationToken>((message, _) => sentEmail = message)
            .Returns(Task.CompletedTask);
        var service = new AdminInvitationEmailService(
            sender.Object,
            Options.Create(new FrontendUrlOptions { BaseUrl = "http://localhost:3000/" }));

        await service.SendInvitationAsync(
            "admin@example.com",
            "<Admin>",
            "a+b&c",
            DateTimeOffset.Parse("2026-12-29T12:00:00Z"));

        Assert.NotNull(sentEmail);
        Assert.Equal("admin@example.com", sentEmail.To);
        Assert.Contains("http://localhost:3000/admin/register?token=a%2Bb%26c", sentEmail.TextBody);
        Assert.Contains("href=\"http://localhost:3000/admin/register?token=a%2Bb%26c\"", sentEmail.HtmlBody);
        Assert.Contains("&lt;Admin&gt;", sentEmail.HtmlBody);
    }

    [Fact]
    public async Task AdminInvitationEmailService_RejectsInvalidFrontendUrlWithoutSending()
    {
        var sender = new Mock<IEmailSender>();
        var service = new AdminInvitationEmailService(
            sender.Object,
            Options.Create(new FrontendUrlOptions { BaseUrl = "not-a-url" }));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SendInvitationAsync(
                "admin@example.com",
                "Admin",
                "invite-token",
                DateTimeOffset.UtcNow.AddHours(48)));

        sender.Verify(
            emailSender => emailSender.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData("http://example.com")]
    [InlineData("https://example.com/?token=unexpected")]
    public async Task AdminInvitationEmailService_RejectsUnsafeFrontendUrl(string baseUrl)
    {
        var sender = new Mock<IEmailSender>();
        var service = new AdminInvitationEmailService(
            sender.Object,
            Options.Create(new FrontendUrlOptions { BaseUrl = baseUrl }));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.SendInvitationAsync(
                "admin@example.com",
                "Admin",
                "invite-token",
                DateTimeOffset.UtcNow.AddHours(48)));

        sender.Verify(
            emailSender => emailSender.SendAsync(It.IsAny<EmailMessage>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task AdminInvitationService_RequiresExplicitReplacementForActiveInvite()
    {
        var existingInvitationId = Guid.NewGuid();
        var existingInvitation = new AdminInvitationEntity
        {
            Id = existingInvitationId,
            Email = "admin@example.com",
            Status = AdminInvitationStatus.Pending,
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
        };
        var repository = new Mock<IAdminInvitationRepository>();
        repository
            .Setup(service => service.GetByEmailAsync("admin@example.com", It.IsAny<CancellationToken>()))
            .Returns(Task.FromResult<dynamic?>(existingInvitation));
        var service = new AdminInvitationService(repository.Object);

        await Assert.ThrowsAsync<ActiveAdminInvitationException>(() =>
            service.GenerateInvitationAsync("admin@example.com", "Alex", "Admin", Guid.NewGuid()));

        var replacement = await service.GenerateInvitationAsync(
            "admin@example.com",
            "Alex",
            "Admin",
            Guid.NewGuid(),
            replaceExisting: true);

        Assert.Equal(existingInvitationId, replacement.ReplacedInvitationId);
        Assert.Equal(AdminInvitationStatus.Pending, existingInvitation.Status);
    }

    [Fact]
    public async Task SmtpEmailSender_FailsClearlyWhenSecretConfigurationIsMissing()
    {
        var sender = new SmtpEmailSender(
            Options.Create(new SmtpEmailOptions
            {
                Host = "smtp-relay.brevo.com",
                Port = 587,
                FromAddress = "verified@example.com"
            }),
            NullLogger<SmtpEmailSender>.Instance);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.SendAsync(new EmailMessage(
                "admin@example.com",
                "Subject",
                "Text",
                "<p>HTML</p>")));

        Assert.Contains("configuration is incomplete", exception.Message);
    }

    [Fact]
    public async Task InviteAdminAsync_SendsInvitationAndReturnsNoBearerToken()
    {
        var adminId = Guid.NewGuid();
        const string token = "private-invitation-token";
        var expiresAt = DateTimeOffset.UtcNow.AddHours(48);
        var invitation = new AdminInvitationIssue(Guid.NewGuid(), token, expiresAt);
        var invitationService = new Mock<IAdminInvitationService>();
        invitationService
            .Setup(service => service.GenerateInvitationAsync(
                "admin@example.com",
                "Alex",
                "Admin",
                adminId,
                48,
                It.IsAny<CancellationToken>(),
                false))
            .ReturnsAsync(invitation);
        var invitationEmailService = new Mock<IAdminInvitationEmailService>();
        invitationEmailService
            .Setup(service => service.SendInvitationAsync(
                "admin@example.com",
                "Alex",
                token,
                expiresAt,
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var auditService = CreateAuditService();
        var serviceUnderTest = CreateAdminAuthService(
            invitationService.Object,
            invitationEmailService.Object,
            adminId,
            auditService.Object);

        var response = await serviceUnderTest.InviteAdminAsync(
            adminId,
            "admin@example.com",
            "Alex",
            "Admin");

        Assert.Equal("admin@example.com", response.Email);
        Assert.Equal(expiresAt, response.ExpiresAt);
        Assert.DoesNotContain(token, JsonSerializer.Serialize(response));
        Assert.DoesNotContain("invitationUrl", JsonSerializer.Serialize(response), StringComparison.OrdinalIgnoreCase);
        invitationEmailService.Verify(
            emailService => emailService.SendInvitationAsync(
                "admin@example.com",
                "Alex",
                token,
                expiresAt,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task InviteAdminAsync_RevokesPendingInvitationWhenEmailDeliveryFails()
    {
        var adminId = Guid.NewGuid();
        var invitation = new AdminInvitationIssue(
            Guid.NewGuid(),
            "private-invitation-token",
            DateTimeOffset.UtcNow.AddHours(48));
        var invitationService = new Mock<IAdminInvitationService>();
        invitationService
            .Setup(service => service.GenerateInvitationAsync(
                "admin@example.com",
                "Alex",
                "Admin",
                adminId,
                48,
                It.IsAny<CancellationToken>(),
                false))
            .ReturnsAsync(invitation);
        invitationService
            .Setup(service => service.RevokeAsync(invitation.Id, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var invitationEmailService = new Mock<IAdminInvitationEmailService>();
        invitationEmailService
            .Setup(service => service.SendInvitationAsync(
                "admin@example.com",
                "Alex",
                invitation.Token,
                invitation.ExpiresAtUtc,
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SMTP unavailable."));
        var serviceUnderTest = CreateAdminAuthService(
            invitationService.Object,
            invitationEmailService.Object,
            adminId,
            CreateAuditService().Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => serviceUnderTest.InviteAdminAsync(
            adminId,
            "admin@example.com",
            "Alex",
            "Admin"));

        invitationService.Verify(
            service => service.RevokeAsync(invitation.Id, CancellationToken.None),
            Times.Once);
    }

    [Fact]
    public async Task InviteAdminAsync_PropagatesActiveInvitationConflictWithoutSendingEmail()
    {
        var adminId = Guid.NewGuid();
        var invitationService = new Mock<IAdminInvitationService>();
        invitationService
            .Setup(service => service.GenerateInvitationAsync(
                "admin@example.com",
                "Alex",
                "Admin",
                adminId,
                48,
                It.IsAny<CancellationToken>(),
                false))
            .ThrowsAsync(new ActiveAdminInvitationException());
        var invitationEmailService = new Mock<IAdminInvitationEmailService>();
        var serviceUnderTest = CreateAdminAuthService(
            invitationService.Object,
            invitationEmailService.Object,
            adminId,
            CreateAuditService().Object);

        await Assert.ThrowsAsync<ActiveAdminInvitationException>(() =>
            serviceUnderTest.InviteAdminAsync(adminId, "admin@example.com", "Alex", "Admin"));

        invitationEmailService.Verify(
            service => service.SendInvitationAsync(
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task InviteAdminAsync_ResendsBeforeRevokingPreviousInvitation()
    {
        var adminId = Guid.NewGuid();
        var previousInvitationId = Guid.NewGuid();
        var invitation = new AdminInvitationIssue(
            Guid.NewGuid(),
            "replacement-invitation-token",
            DateTimeOffset.UtcNow.AddHours(48),
            previousInvitationId);
        var actions = new List<string>();
        var invitationService = new Mock<IAdminInvitationService>();
        invitationService
            .Setup(service => service.GenerateInvitationAsync(
                "admin@example.com",
                "Alex",
                "Admin",
                adminId,
                48,
                It.IsAny<CancellationToken>(),
                true))
            .ReturnsAsync(invitation);
        invitationService
            .Setup(service => service.RevokeAsync(previousInvitationId, It.IsAny<CancellationToken>()))
            .Callback<Guid, CancellationToken>((_, _) => actions.Add("revoke"))
            .Returns(Task.CompletedTask);
        var invitationEmailService = new Mock<IAdminInvitationEmailService>();
        invitationEmailService
            .Setup(service => service.SendInvitationAsync(
                "admin@example.com",
                "Alex",
                invitation.Token,
                invitation.ExpiresAtUtc,
                It.IsAny<CancellationToken>()))
            .Callback<string, string, string, DateTimeOffset, CancellationToken>(
                (_, _, _, _, _) => actions.Add("send"))
            .Returns(Task.CompletedTask);
        var serviceUnderTest = CreateAdminAuthService(
            invitationService.Object,
            invitationEmailService.Object,
            adminId,
            CreateAuditService().Object);

        var response = await serviceUnderTest.InviteAdminAsync(
            adminId,
            "admin@example.com",
            "Alex",
            "Admin",
            resendExisting: true);

        Assert.Equal(new[] { "send", "revoke" }, actions);
        Assert.Contains("poprzednie unieważniono", response.Message);
        invitationService.Verify(
            service => service.GenerateInvitationAsync(
                "admin@example.com",
                "Alex",
                "Admin",
                adminId,
                48,
                It.IsAny<CancellationToken>(),
                true),
            Times.Once);
    }

    [Fact]
    public async Task InviteAdminAsync_LeavesPreviousInvitationActiveWhenReplacementEmailFails()
    {
        var adminId = Guid.NewGuid();
        var previousInvitationId = Guid.NewGuid();
        var invitation = new AdminInvitationIssue(
            Guid.NewGuid(),
            "replacement-invitation-token",
            DateTimeOffset.UtcNow.AddHours(48),
            previousInvitationId);
        var invitationService = new Mock<IAdminInvitationService>();
        invitationService
            .Setup(service => service.GenerateInvitationAsync(
                "admin@example.com",
                "Alex",
                "Admin",
                adminId,
                48,
                It.IsAny<CancellationToken>(),
                true))
            .ReturnsAsync(invitation);
        invitationService
            .Setup(service => service.RevokeAsync(invitation.Id, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var invitationEmailService = new Mock<IAdminInvitationEmailService>();
        invitationEmailService
            .Setup(service => service.SendInvitationAsync(
                "admin@example.com",
                "Alex",
                invitation.Token,
                invitation.ExpiresAtUtc,
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SMTP unavailable."));
        var serviceUnderTest = CreateAdminAuthService(
            invitationService.Object,
            invitationEmailService.Object,
            adminId,
            CreateAuditService().Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => serviceUnderTest.InviteAdminAsync(
            adminId,
            "admin@example.com",
            "Alex",
            "Admin",
            resendExisting: true));

        invitationService.Verify(
            service => service.RevokeAsync(invitation.Id, CancellationToken.None),
            Times.Once);
        invitationService.Verify(
            service => service.RevokeAsync(previousInvitationId, It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private static AdminAuthService CreateAdminAuthService(
        IAdminInvitationService invitationService,
        IAdminInvitationEmailService invitationEmailService,
        Guid adminId,
        IAuditService auditService)
    {
        var authRepository = new Mock<IAdminAuthRepository>();
        authRepository
            .Setup(repository => repository.GetAdminByIdAsync(adminId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new User(
                adminId,
                "super-admin",
                "super-admin@example.com",
                "Super",
                "Admin",
                UserRole.Admin,
                true,
                false,
                string.Empty,
                string.Empty,
                UserStatus.Active));
        authRepository
            .Setup(repository => repository.IsUserSuperAdminAsync(adminId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        return new AdminAuthService(
            invitationService,
            invitationEmailService,
            Mock.Of<ITwoFactorService>(),
            Mock.Of<IEncryptionService>(),
            Mock.Of<IJwtTokenGenerator>(),
            authRepository.Object,
            auditService,
            Mock.Of<IRedisSessionService>(),
            Mock.Of<ILogger<AdminAuthService>>());
    }

    private static Mock<IAuditService> CreateAuditService()
    {
        var auditService = new Mock<IAuditService>();
        auditService
            .Setup(service => service.LogAdminActionAsync(
                It.IsAny<AdminAuditEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return auditService;
    }
}
