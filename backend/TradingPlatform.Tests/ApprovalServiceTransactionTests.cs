using AutoMapper;
using Microsoft.Extensions.Logging;
using Moq;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Core.Services;

namespace TradingPlatform.Tests;

public sealed class ApprovalServiceTransactionTests
{
    [Fact]
    public async Task ApproveAsync_PersistsDecisionCommentWithinTransaction()
    {
        var requestId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var targetUserId = Guid.NewGuid();
        var request = new AdminRequest(
            requestId,
            "User",
            targetUserId,
            Guid.NewGuid(),
            null,
            AdminRequestActionType.Delete,
            null,
            AdminRequestStatus.Pending,
            DateTimeOffset.UtcNow,
            null);
        var sequence = new List<string>();
        var requests = new Mock<IAdminRequestRepository>();
        requests.Setup(repository => repository.GetByIdAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(request);
        requests.Setup(repository => repository.AddCommentAsync(
                It.IsAny<AdminRequestComment>(),
                It.IsAny<CancellationToken>()))
            .Callback<AdminRequestComment, CancellationToken>((comment, _) =>
            {
                Assert.Equal(AdminRequestCommentKind.Approval, comment.Kind);
                Assert.Equal("Reviewed and approved.", comment.Text);
                sequence.Add("decision-comment");
            })
            .Returns(Task.CompletedTask);
        requests.Setup(repository => repository.UpdateAsync(
                It.IsAny<AdminRequest>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("update-request"))
            .Returns(Task.CompletedTask);
        requests.Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("save"))
            .Returns(Task.CompletedTask);

        var userHandler = new Mock<IUserApprovalHandler>();
        userHandler.Setup(handler => handler.ExecuteApprovedDeleteAsync(
                targetUserId,
                request,
                adminId,
                It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("user-action"))
            .Returns(Task.CompletedTask);
        var auditService = new Mock<IAuditService>();
        auditService.Setup(service => service.LogAdminActionAsync(
                It.IsAny<AdminAuditEvent>(),
                It.IsAny<CancellationToken>()))
            .Callback<AdminAuditEvent, CancellationToken>((auditEvent, _) =>
            {
                Assert.Equal(AuditOutcome.Succeeded, auditEvent.Outcome);
                sequence.Add("success-audit");
            })
            .Returns(Task.CompletedTask);

        var transactionManager = new Mock<ITransactionManager>();
        transactionManager.Setup(manager => manager.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("begin"))
            .Returns(Task.CompletedTask);
        transactionManager.Setup(manager => manager.CommitAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("commit"))
            .Returns(Task.CompletedTask);
        transactionManager.Setup(manager => manager.RollbackAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var mapper = new Mock<IMapper>();
        mapper.Setup(map => map.Map<TradingPlatform.Core.Dtos.AdminRequestDto>(It.IsAny<AdminRequest>()))
            .Returns(new TradingPlatform.Core.Dtos.AdminRequestDto(
                requestId,
                "User",
                targetUserId,
                request.RequestedByAdminId,
                adminId,
                request.Action.ToString(),
                null,
                AdminRequestStatus.Approved.ToString(),
                request.CreatedAtUtc,
                DateTimeOffset.UtcNow));
        var service = new ApprovalService(
            requests.Object,
            auditService.Object,
            Mock.Of<IInstrumentRepository>(),
            Mock.Of<IAdminAuthRepository>(),
            userHandler.Object,
            transactionManager.Object,
            mapper.Object,
            Mock.Of<ILogger<ApprovalService>>());

        await service.ApproveAsync(
            requestId,
            adminId,
            Mock.Of<IInstrumentService>(),
            decisionComment: "Reviewed and approved.");

        Assert.Equal(
            new[] { "begin", "user-action", "decision-comment", "update-request", "success-audit", "save", "commit" },
            sequence);
        transactionManager.Verify(manager => manager.RollbackAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RejectAsync_PersistsDecisionCommentWithinTransaction()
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
        var sequence = new List<string>();
        var requests = new Mock<IAdminRequestRepository>();
        requests.Setup(repository => repository.GetByIdAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(request);
        requests.Setup(repository => repository.AddCommentAsync(
                It.IsAny<AdminRequestComment>(),
                It.IsAny<CancellationToken>()))
            .Callback<AdminRequestComment, CancellationToken>((comment, _) =>
            {
                Assert.Equal(AdminRequestCommentKind.Rejection, comment.Kind);
                Assert.Equal("Not approved because of the review.", comment.Text);
                sequence.Add("decision-comment");
            })
            .Returns(Task.CompletedTask);
        requests.Setup(repository => repository.UpdateAsync(
                It.IsAny<AdminRequest>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("update-request"))
            .Returns(Task.CompletedTask);
        requests.Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("save"))
            .Returns(Task.CompletedTask);

        var auditService = new Mock<IAuditService>();
        auditService.Setup(service => service.LogAdminActionAsync(
                It.IsAny<AdminAuditEvent>(),
                It.IsAny<CancellationToken>()))
            .Callback<AdminAuditEvent, CancellationToken>((auditEvent, _) =>
            {
                Assert.Equal(AuditOutcome.Succeeded, auditEvent.Outcome);
                sequence.Add("success-audit");
            })
            .Returns(Task.CompletedTask);

        var transactionManager = new Mock<ITransactionManager>();
        transactionManager.Setup(manager => manager.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("begin"))
            .Returns(Task.CompletedTask);
        transactionManager.Setup(manager => manager.CommitAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("commit"))
            .Returns(Task.CompletedTask);
        transactionManager.Setup(manager => manager.RollbackAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var mapper = new Mock<IMapper>();
        mapper.Setup(map => map.Map<TradingPlatform.Core.Dtos.AdminRequestDto>(It.IsAny<AdminRequest>()))
            .Returns(new TradingPlatform.Core.Dtos.AdminRequestDto(
                requestId,
                "Instrument",
                request.EntityId,
                request.RequestedByAdminId,
                adminId,
                request.Action.ToString(),
                null,
                AdminRequestStatus.Rejected.ToString(),
                request.CreatedAtUtc,
                DateTimeOffset.UtcNow));
        var service = new ApprovalService(
            requests.Object,
            auditService.Object,
            Mock.Of<IInstrumentRepository>(),
            Mock.Of<IAdminAuthRepository>(),
            Mock.Of<IUserApprovalHandler>(),
            transactionManager.Object,
            mapper.Object,
            Mock.Of<ILogger<ApprovalService>>());

        await service.RejectAsync(requestId, adminId, "Not approved because of the review.");

        Assert.Equal(
            new[] { "begin", "decision-comment", "update-request", "success-audit", "save", "commit" },
            sequence);
        transactionManager.Verify(manager => manager.RollbackAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ApproveAsync_RollsBackBeforePersistingFailureAudit()
    {
        var requestId = Guid.NewGuid();
        var approvedByAdminId = Guid.NewGuid();
        var targetUserId = Guid.NewGuid();
        var request = new AdminRequest(
            requestId,
            "User",
            targetUserId,
            Guid.NewGuid(),
            null,
            AdminRequestActionType.Delete,
            "test",
            AdminRequestStatus.Pending,
            DateTimeOffset.UtcNow,
            null);
        var sequence = new List<string>();
        var requests = new Mock<IAdminRequestRepository>();
        requests.Setup(repository => repository.GetByIdAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(request);
        var userHandler = new Mock<IUserApprovalHandler>();
        userHandler
            .Setup(handler => handler.ExecuteApprovedDeleteAsync(
                targetUserId,
                request,
                approvedByAdminId,
                It.IsAny<CancellationToken>()))
            .Callback<Guid, AdminRequest, Guid, CancellationToken>((_, _, _, _) =>
                sequence.Add("user-action"))
            .ThrowsAsync(new InvalidOperationException("Action failed"));
        var transactionManager = new Mock<ITransactionManager>();
        transactionManager
            .Setup(manager => manager.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("begin"))
            .Returns(Task.CompletedTask);
        transactionManager
            .Setup(manager => manager.RollbackAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("rollback"))
            .Returns(Task.CompletedTask);
        transactionManager
            .Setup(manager => manager.CommitAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var auditService = new Mock<IAuditService>();
        auditService
            .Setup(service => service.LogAdminActionAsync(
                It.IsAny<AdminAuditEvent>(),
                It.IsAny<CancellationToken>()))
            .Callback<AdminAuditEvent, CancellationToken>((auditEvent, _) =>
                sequence.Add(auditEvent.Outcome == AuditOutcome.Failed ? "failure-audit" : "success-audit"))
            .Returns(Task.CompletedTask);
        var service = new ApprovalService(
            requests.Object,
            auditService.Object,
            Mock.Of<IInstrumentRepository>(),
            Mock.Of<IAdminAuthRepository>(),
            userHandler.Object,
            transactionManager.Object,
            Mock.Of<IMapper>(),
            Mock.Of<ILogger<ApprovalService>>());

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApproveAsync(
            requestId,
            approvedByAdminId,
            Mock.Of<IInstrumentService>()));

        Assert.Equal(new[] { "begin", "user-action", "rollback", "failure-audit" }, sequence);
        transactionManager.Verify(manager => manager.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
