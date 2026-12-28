using AutoMapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Core.Services;
using TradingPlatform.Data.Context;
using TradingPlatform.Data.Entities;
using TradingPlatform.Data.Repositories;

namespace TradingPlatform.Tests;

public sealed class AdminRequestCommentTests
{
    [Fact]
    public async Task Repository_PersistsCommentsWithAuthorsInChronologicalOrder()
    {
        var options = new DbContextOptionsBuilder<TradingPlatformDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var requestId = Guid.NewGuid();
        var firstAdminId = Guid.NewGuid();
        var secondAdminId = Guid.NewGuid();
        var firstCommentId = Guid.NewGuid();
        var secondCommentId = Guid.NewGuid();
        var createdAt = DateTimeOffset.UtcNow;

        await using var context = new TradingPlatformDbContext(options);
        await context.Database.EnsureCreatedAsync();
        context.Users.AddRange(
            CreateUser(firstAdminId, "first-admin", "First", "Admin"),
            CreateUser(secondAdminId, "second-admin", "Second", "Admin"));
        context.AdminRequests.Add(new AdminRequestEntity
        {
            Id = requestId,
            EntityType = "Instrument",
            RequestedByAdminId = firstAdminId,
            Action = AdminRequestActionType.Block,
            Status = AdminRequestStatus.Pending,
            CreatedAtUtc = createdAt
        });
        await context.SaveChangesAsync();

        var repository = new SqlAdminRequestRepository(context);
        await repository.AddCommentAsync(new AdminRequestComment(
            secondCommentId,
            requestId,
            secondAdminId,
            "Second comment",
            AdminRequestCommentKind.Discussion,
            createdAt.AddMinutes(2)));
        await repository.AddCommentAsync(new AdminRequestComment(
            firstCommentId,
            requestId,
            firstAdminId,
            "First comment",
            AdminRequestCommentKind.Discussion,
            createdAt));
        await repository.SaveChangesAsync();

        var comments = await repository.GetCommentsAsync(requestId);

        Assert.Collection(
            comments,
            first =>
            {
                Assert.Equal(firstCommentId, first.Id);
                Assert.Equal("first-admin", first.AuthorUserName);
                Assert.Equal("First Admin", first.AuthorDisplayName);
                Assert.Equal("First comment", first.Text);
            },
            second =>
            {
                Assert.Equal(secondCommentId, second.Id);
                Assert.Equal("second-admin", second.AuthorUserName);
                Assert.Equal("Second Admin", second.AuthorDisplayName);
                Assert.Equal("Second comment", second.Text);
            });
    }

    [Fact]
    public async Task AddCommentAsync_TrimsTextAndReturnsPersistedAuthorDetails()
    {
        var requestId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var request = new AdminRequest(
            requestId,
            "Instrument",
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            AdminRequestActionType.Block,
            null,
            AdminRequestStatus.Pending,
            DateTimeOffset.UtcNow,
            null);
        AdminRequestComment? addedComment = null;
        var repository = new Mock<IAdminRequestRepository>();
        repository.Setup(x => x.GetByIdAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(request);
        repository.Setup(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        repository.Setup(x => x.AddCommentAsync(
                It.IsAny<AdminRequestComment>(),
                It.IsAny<CancellationToken>()))
            .Callback<AdminRequestComment, CancellationToken>((comment, _) => addedComment = comment)
            .Returns(Task.CompletedTask);
        repository.Setup(x => x.GetCommentsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => new[]
            {
                addedComment! with
                {
                    AuthorUserName = "reviewer",
                    AuthorDisplayName = "Review Admin"
                }
            });
        var service = CreateService(repository.Object);

        var result = await service.AddCommentAsync(requestId, adminId, "  Looks good  ");

        Assert.NotNull(addedComment);
        Assert.Equal("Looks good", addedComment.Text);
        Assert.Equal(AdminRequestCommentKind.Discussion, addedComment.Kind);
        Assert.Equal("Review Admin", result.AuthorDisplayName);
        Assert.Equal("reviewer", result.AuthorUserName);
        repository.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task AddCommentAsync_RejectsInvalidText(string text)
    {
        var requestId = Guid.NewGuid();
        var request = new AdminRequest(
            requestId,
            "Instrument",
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            AdminRequestActionType.Block,
            null,
            AdminRequestStatus.Pending,
            DateTimeOffset.UtcNow,
            null);
        var repository = new Mock<IAdminRequestRepository>();
        repository.Setup(x => x.GetByIdAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(request);
        var service = CreateService(repository.Object);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.AddCommentAsync(requestId, Guid.NewGuid(), text));

        repository.Verify(x => x.AddCommentAsync(
            It.IsAny<AdminRequestComment>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AddCommentAsync_RejectsTextLongerThanTwoThousandCharacters()
    {
        var requestId = Guid.NewGuid();
        var request = new AdminRequest(
            requestId,
            "Instrument",
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            AdminRequestActionType.Block,
            null,
            AdminRequestStatus.Pending,
            DateTimeOffset.UtcNow,
            null);
        var repository = new Mock<IAdminRequestRepository>();
        repository.Setup(x => x.GetByIdAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(request);
        var service = CreateService(repository.Object);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.AddCommentAsync(requestId, Guid.NewGuid(), new string('x', 2001)));

        repository.Verify(x => x.AddCommentAsync(
            It.IsAny<AdminRequestComment>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(AdminRequestStatus.Approved)]
    [InlineData(AdminRequestStatus.Rejected)]
    public async Task AddCommentAsync_RejectsClosedRequests(AdminRequestStatus status)
    {
        var requestId = Guid.NewGuid();
        var request = new AdminRequest(
            requestId,
            "Instrument",
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            AdminRequestActionType.Block,
            null,
            status,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);
        var repository = new Mock<IAdminRequestRepository>();
        repository.Setup(x => x.GetByIdAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(request);
        var service = CreateService(repository.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.AddCommentAsync(requestId, Guid.NewGuid(), "A valid discussion comment"));

        repository.Verify(x => x.AddCommentAsync(
            It.IsAny<AdminRequestComment>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Too short")]
    [InlineData("          ")]
    public async Task RejectAsync_RequiresAValidDecisionComment(string reason)
    {
        var requestId = Guid.NewGuid();
        var request = new AdminRequest(
            requestId,
            "Instrument",
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            AdminRequestActionType.Block,
            null,
            AdminRequestStatus.Pending,
            DateTimeOffset.UtcNow,
            null);
        var repository = new Mock<IAdminRequestRepository>();
        repository.Setup(x => x.GetByIdAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(request);
        var service = CreateService(repository.Object);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.RejectAsync(requestId, Guid.NewGuid(), reason));

        repository.Verify(x => x.AddCommentAsync(
            It.IsAny<AdminRequestComment>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task GetCommentsAsync_ReturnsHistoryForClosedRequests()
    {
        var requestId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var request = new AdminRequest(
            requestId,
            "Instrument",
            Guid.NewGuid(),
            Guid.NewGuid(),
            adminId,
            AdminRequestActionType.Block,
            null,
            AdminRequestStatus.Rejected,
            DateTimeOffset.UtcNow,
            DateTimeOffset.UtcNow);
        var rejectionComment = new AdminRequestComment(
            Guid.NewGuid(),
            requestId,
            adminId,
            "Rejection reason",
            AdminRequestCommentKind.Rejection,
            DateTimeOffset.UtcNow,
            "reviewer",
            "Review Admin");
        var repository = new Mock<IAdminRequestRepository>();
        repository.Setup(x => x.GetByIdAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(request);
        repository.Setup(x => x.GetCommentsAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { rejectionComment });
        var service = CreateService(repository.Object);

        var history = await service.GetCommentsAsync(requestId);

        var comment = Assert.Single(history);
        Assert.Equal("Rejection", comment.Kind);
        Assert.Equal("Rejection reason", comment.Text);
    }

    private static ApprovalService CreateService(IAdminRequestRepository repository)
    {
        var audit = new Mock<IAuditService>();
        audit.Setup(x => x.LogAdminActionAsync(
                It.IsAny<AdminAuditEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var transaction = new Mock<ITransactionManager>();
        transaction.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        transaction.Setup(x => x.CommitAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        transaction.Setup(x => x.RollbackAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return new ApprovalService(
            repository,
            audit.Object,
            Mock.Of<IInstrumentRepository>(),
            Mock.Of<IAdminAuthRepository>(),
            Mock.Of<IUserApprovalHandler>(),
            transaction.Object,
            Mock.Of<IMapper>(),
            Mock.Of<ILogger<ApprovalService>>());
    }

    private static UserEntity CreateUser(Guid id, string userName, string firstName, string lastName)
        => new()
        {
            Id = id,
            UserName = userName,
            Email = $"{userName}@example.com",
            FirstName = firstName,
            LastName = lastName,
            PasswordHash = "hashed-password",
            EmailConfirmed = true,
            TwoFactorEnabled = false,
            SecurityStamp = Guid.NewGuid().ToString("N"),
            Status = UserStatus.Active,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };
}
