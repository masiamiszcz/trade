using AutoMapper;
using Microsoft.Extensions.Logging;
using Moq;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Core.Services;

namespace TradingPlatform.Tests;

public sealed class InstrumentRequestWorkflowTests
{
    [Fact]
    public async Task RequestCreateAsync_ReturnsThePendingRequestIdAsInstrumentId()
    {
        var requestId = Guid.NewGuid();
        var adminId = Guid.NewGuid();
        var instrumentRepository = new Mock<IInstrumentRepository>();
        instrumentRepository
            .Setup(repository => repository.GetBySymbolAsync("ABC", InstrumentType.Crypto, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Instrument?)null);
        var approvalService = new Mock<IApprovalService>();
        approvalService
            .Setup(service => service.CreateRequestAsync(
                "Instrument",
                null,
                AdminRequestActionType.Create,
                adminId,
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AdminRequestDto(
                requestId,
                "Instrument",
                null,
                adminId,
                null,
                AdminRequestActionType.Create.ToString(),
                null,
                AdminRequestStatus.Pending.ToString(),
                DateTimeOffset.UtcNow,
                null));
        var service = CreateInstrumentService(
            instrumentRepository: instrumentRepository.Object,
            approvalService: approvalService.Object);

        var result = await service.RequestCreateAsync(
            new CreateInstrumentRequest("ABC", "ABC Asset", "Description", "Crypto", "Crypto", "ABC", "USD"),
            adminId);

        Assert.Equal(requestId, result.Id);
        approvalService.Verify(requestService => requestService.CreateRequestAsync(
            "Instrument",
            null,
            AdminRequestActionType.Create,
            adminId,
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RequestApprovalAsync_CreatesRequestAndChangesInstrumentWithinOneTransaction()
    {
        var instrument = CreateDraftInstrument();
        var adminId = Guid.NewGuid();
        var sequence = new List<string>();
        var instrumentRepository = new Mock<IInstrumentRepository>();
        instrumentRepository
            .Setup(repository => repository.GetByIdAsync(instrument.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(instrument);
        instrumentRepository
            .Setup(repository => repository.UpdateAsync(
                It.Is<Instrument>(updated => updated.Status == InstrumentStatus.PendingApproval),
                It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("update-instrument"))
            .Returns(Task.CompletedTask);
        instrumentRepository
            .Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("save-instrument"))
            .Returns(Task.CompletedTask);

        var approvalService = new Mock<IApprovalService>();
        approvalService
            .Setup(service => service.CreateRequestAsync(
                "Instrument",
                instrument.Id,
                AdminRequestActionType.RequestApproval,
                adminId,
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("create-request"))
            .ReturnsAsync(new AdminRequestDto(
                Guid.NewGuid(),
                "Instrument",
                instrument.Id,
                adminId,
                null,
                AdminRequestActionType.RequestApproval.ToString(),
                null,
                AdminRequestStatus.Pending.ToString(),
                DateTimeOffset.UtcNow,
                null));

        var transactionManager = new Mock<ITransactionManager>();
        transactionManager
            .Setup(manager => manager.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("begin"))
            .Returns(Task.CompletedTask);
        transactionManager
            .Setup(manager => manager.CommitAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("commit"))
            .Returns(Task.CompletedTask);
        transactionManager
            .Setup(manager => manager.RollbackAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("rollback"))
            .Returns(Task.CompletedTask);
        var mapper = new Mock<IMapper>();
        mapper.Setup(mapping => mapping.Map<InstrumentDto>(It.IsAny<Instrument>()))
            .Returns(CreateInstrumentDto(instrument.Id, InstrumentStatus.PendingApproval));
        var service = CreateInstrumentService(
            instrumentRepository: instrumentRepository.Object,
            approvalService: approvalService.Object,
            transactionManager: transactionManager.Object,
            mapper: mapper.Object);

        var result = await service.RequestApprovalAsync(instrument.Id, adminId);

        Assert.Equal(InstrumentStatus.PendingApproval.ToString(), result.Status);
        Assert.Equal(
            new[] { "begin", "create-request", "update-instrument", "save-instrument", "commit" },
            sequence);
        transactionManager.Verify(manager => manager.RollbackAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ApproveAsync_UsesRequestIdForCreatedInstrumentWhenEntityIdIsNull()
    {
        var requestId = Guid.NewGuid();
        var requestedByAdminId = Guid.NewGuid();
        var approvingAdminId = Guid.NewGuid();
        const string payloadJson = "{\"symbol\":\"ABC\"}";
        var request = new AdminRequest(
            requestId,
            "Instrument",
            null,
            requestedByAdminId,
            null,
            AdminRequestActionType.Create,
            null,
            AdminRequestStatus.Pending,
            DateTimeOffset.UtcNow,
            null,
            payloadJson);
        var requestRepository = new Mock<IAdminRequestRepository>();
        requestRepository
            .Setup(repository => repository.GetByIdAsync(requestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(request);
        requestRepository
            .Setup(repository => repository.UpdateAsync(It.IsAny<AdminRequest>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        requestRepository
            .Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var instrumentService = new Mock<IInstrumentService>();
        instrumentService
            .Setup(service => service.ExecuteApprovedCreateAsync(
                requestId,
                payloadJson,
                requestedByAdminId,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateInstrumentDto(requestId, InstrumentStatus.Approved));
        var transactionManager = new Mock<ITransactionManager>();
        transactionManager
            .Setup(manager => manager.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        transactionManager
            .Setup(manager => manager.CommitAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        transactionManager
            .Setup(manager => manager.RollbackAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var mapper = new Mock<IMapper>();
        mapper.Setup(mapping => mapping.Map<AdminRequestDto>(It.IsAny<AdminRequest>()))
            .Returns(new AdminRequestDto(
                requestId,
                "Instrument",
                null,
                requestedByAdminId,
                approvingAdminId,
                AdminRequestActionType.Create.ToString(),
                null,
                AdminRequestStatus.Approved.ToString(),
                request.CreatedAtUtc,
                DateTimeOffset.UtcNow));
        var auditService = new Mock<IAuditService>();
        auditService
            .Setup(audit => audit.LogAdminActionAsync(
                It.IsAny<AdminAuditEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var service = new ApprovalService(
            requestRepository.Object,
            auditService.Object,
            Mock.Of<IInstrumentRepository>(),
            Mock.Of<IAdminAuthRepository>(),
            Mock.Of<IUserApprovalHandler>(),
            transactionManager.Object,
            mapper.Object,
            Mock.Of<ILogger<ApprovalService>>());

        await service.ApproveAsync(requestId, approvingAdminId, instrumentService.Object);

        instrumentService.Verify(instrument => instrument.ExecuteApprovedCreateAsync(
            requestId,
            payloadJson,
            requestedByAdminId,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RequestApprovalAsync_RollsBackIfInstrumentStatusCannotBeSaved()
    {
        var instrument = CreateDraftInstrument();
        var adminId = Guid.NewGuid();
        var sequence = new List<string>();
        var instrumentRepository = new Mock<IInstrumentRepository>();
        instrumentRepository
            .Setup(repository => repository.GetByIdAsync(instrument.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(instrument);
        instrumentRepository
            .Setup(repository => repository.UpdateAsync(It.IsAny<Instrument>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        instrumentRepository
            .Setup(repository => repository.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("save-failed"))
            .ThrowsAsync(new InvalidOperationException("Save failed."));
        var approvalService = new Mock<IApprovalService>();
        approvalService
            .Setup(service => service.CreateRequestAsync(
                "Instrument",
                instrument.Id,
                AdminRequestActionType.RequestApproval,
                adminId,
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("create-request"))
            .ReturnsAsync(new AdminRequestDto(
                Guid.NewGuid(),
                "Instrument",
                instrument.Id,
                adminId,
                null,
                AdminRequestActionType.RequestApproval.ToString(),
                null,
                AdminRequestStatus.Pending.ToString(),
                DateTimeOffset.UtcNow,
                null));
        var auditService = new Mock<IAuditService>();
        auditService
            .Setup(audit => audit.LogAdminActionAsync(
                It.Is<AdminAuditEvent>(auditEvent =>
                    auditEvent.Action == AdminAuditAction.AdminRequestCreated &&
                    auditEvent.Outcome == AuditOutcome.Failed &&
                    auditEvent.TargetId == instrument.Id &&
                    auditEvent.ErrorCode == "INSTRUMENT_APPROVAL_REQUEST_FAILED"),
                It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("failure-audit"))
            .Returns(Task.CompletedTask);
        var transactionManager = new Mock<ITransactionManager>();
        transactionManager
            .Setup(manager => manager.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("begin"))
            .Returns(Task.CompletedTask);
        transactionManager
            .Setup(manager => manager.RollbackAsync(It.IsAny<CancellationToken>()))
            .Callback(() => sequence.Add("rollback"))
            .Returns(Task.CompletedTask);
        var service = CreateInstrumentService(
            instrumentRepository: instrumentRepository.Object,
            approvalService: approvalService.Object,
            auditService: auditService.Object,
            transactionManager: transactionManager.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.RequestApprovalAsync(instrument.Id, adminId));

        Assert.Equal(new[] { "begin", "create-request", "save-failed", "rollback", "failure-audit" }, sequence);
        transactionManager.Verify(manager => manager.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private static InstrumentService CreateInstrumentService(
        IInstrumentRepository? instrumentRepository = null,
        IApprovalService? approvalService = null,
        IAuditService? auditService = null,
        ITransactionManager? transactionManager = null,
        IMapper? mapper = null)
        => new(
            instrumentRepository ?? Mock.Of<IInstrumentRepository>(),
            Mock.Of<IAdminRequestRepository>(),
            approvalService ?? Mock.Of<IApprovalService>(),
            auditService ?? Mock.Of<IAuditService>(),
            transactionManager ?? Mock.Of<ITransactionManager>(),
            mapper ?? Mock.Of<IMapper>(),
            Mock.Of<ILogger<InstrumentService>>());

    private static Instrument CreateDraftInstrument()
        => new(
            Guid.NewGuid(),
            "ABC",
            "ABC Asset",
            "Description",
            InstrumentType.Crypto,
            AccountPillar.Crypto,
            "ABC",
            "USD",
            InstrumentStatus.Draft,
            false,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow);

    private static InstrumentDto CreateInstrumentDto(Guid id, InstrumentStatus status)
        => new(
            id,
            "ABC",
            "ABC Asset",
            "Description",
            InstrumentType.Crypto.ToString(),
            AccountPillar.Crypto.ToString(),
            "ABC",
            "USD",
            status.ToString(),
            false,
            Guid.NewGuid(),
            DateTimeOffset.UtcNow);
}
