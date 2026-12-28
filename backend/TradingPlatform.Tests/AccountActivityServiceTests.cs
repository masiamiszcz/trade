using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Services;
using TradingPlatform.Data.UnitOfWork;

namespace TradingPlatform.Tests;

public sealed class AccountActivityServiceTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid SourceAccountId = Guid.NewGuid();
    private static readonly Guid DestinationAccountId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task DepositAsync_UpdatesBalanceAndAddsHistoryEntryAtomically()
    {
        var (service, unitOfWork, accountRepository, activityRepository, _, _, auditService) = CreateService();
        var account = CreateAccount(SourceAccountId, "USD", 100m);
        Account? updatedAccount = null;
        AccountActivity? addedActivity = null;

        unitOfWork.SetupGet(x => x.Accounts).Returns(accountRepository.Object);
        accountRepository.Setup(x => x.GetByIdAsync(SourceAccountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(account);
        accountRepository.Setup(x => x.UpdateAsync(It.IsAny<Account>(), It.IsAny<CancellationToken>()))
            .Callback<Account, CancellationToken>((updated, _) => updatedAccount = updated)
            .Returns(Task.CompletedTask);
        activityRepository.Setup(x => x.AddAsync(It.IsAny<AccountActivity>(), It.IsAny<CancellationToken>()))
            .Callback<AccountActivity, CancellationToken>((activity, _) => addedActivity = activity)
            .Returns(Task.CompletedTask);

        var result = await service.DepositAsync(UserId, SourceAccountId, 25m, "Test deposit");

        Assert.True(result.IsSuccess);
        Assert.Equal(125m, updatedAccount!.AvailableBalance);
        Assert.Equal(25m, addedActivity!.Amount);
        Assert.Equal(125m, addedActivity.BalanceAfter);
        Assert.Equal("Deposit", addedActivity.ActivityType);
        auditService.Verify(
            x => x.LogUserActionAsync(
                It.Is<UserAuditEvent>(audit =>
                    audit.UserId == UserId
                    && audit.Action == "AccountDepositCompleted"
                    && audit.Outcome == AuditOutcome.Succeeded
                    && audit.EntityType == "AccountTransfer"
                    && audit.EntityId == addedActivity.ReferenceId),
                It.IsAny<CancellationToken>()),
            Times.Once);
        unitOfWork.Verify(x => x.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task WithdrawAsync_RejectsInsufficientBalanceWithoutWritingHistory()
    {
        var (service, unitOfWork, accountRepository, activityRepository, _, _, auditService) = CreateService();
        var account = CreateAccount(SourceAccountId, "USD", 10m);

        unitOfWork.SetupGet(x => x.Accounts).Returns(accountRepository.Object);
        accountRepository.Setup(x => x.GetByIdAsync(SourceAccountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(account);

        var result = await service.WithdrawAsync(UserId, SourceAccountId, 11m, null);

        Assert.False(result.IsSuccess);
        Assert.Equal("InsufficientFunds", result.ErrorCode);
        auditService.Verify(
            x => x.LogUserActionAsync(
                It.Is<UserAuditEvent>(audit =>
                    audit.UserId == UserId
                    && audit.Action == "AccountWithdrawalFailed"
                    && audit.Outcome == AuditOutcome.Failed
                    && audit.ErrorCode == "INSUFFICIENTFUNDS"),
                It.IsAny<CancellationToken>()),
            Times.Once);
        activityRepository.Verify(
            x => x.AddAsync(It.IsAny<AccountActivity>(), It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(x => x.RollbackAsync(It.IsAny<CancellationToken>()), Times.Once);
        unitOfWork.Verify(x => x.CommitAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task TransferAsync_ConvertsCurrencyAndWritesBothSidesOfLedger()
    {
        var (service, unitOfWork, accountRepository, activityRepository, transferRepository, exchange, auditService) =
            CreateService();
        var source = CreateAccount(SourceAccountId, "USD", 1_000m);
        var destination = CreateAccount(DestinationAccountId, "EUR", 10m);
        var updatedAccounts = new List<Account>();
        var activities = new List<AccountActivity>();
        exchange.Setup(x => x.GetQuoteAsync(
                "USD", "EUR", 100m, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CurrencyConversionQuote("USD", "EUR", 0.9m, 90m));
        unitOfWork.SetupGet(x => x.Accounts).Returns(accountRepository.Object);
        accountRepository.Setup(x => x.GetByIdAsync(SourceAccountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(source);
        accountRepository.Setup(x => x.GetByIdAsync(DestinationAccountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(destination);
        accountRepository.Setup(x => x.UpdateAsync(It.IsAny<Account>(), It.IsAny<CancellationToken>()))
            .Callback<Account, CancellationToken>((updated, _) => updatedAccounts.Add(updated))
            .Returns(Task.CompletedTask);
        activityRepository.Setup(x => x.AddAsync(It.IsAny<AccountActivity>(), It.IsAny<CancellationToken>()))
            .Callback<AccountActivity, CancellationToken>((activity, _) => activities.Add(activity))
            .Returns(Task.CompletedTask);
        transferRepository.Setup(x => x.AddAsync(It.IsAny<AccountTransfer>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var quote = await service.GetTransferQuoteAsync(UserId, SourceAccountId, DestinationAccountId, 100m);
        Assert.True(quote.IsSuccess);

        var result = await service.TransferAsync(UserId, new AccountTransferRequestDto(
            SourceAccountId,
            DestinationAccountId,
            quote.Data!.SourceAmount,
            quote.Data.DestinationAmount,
            quote.Data.ExchangeRate,
            quote.Data.ExpiresAtUtc,
            null));

        Assert.True(result.IsSuccess);
        Assert.Equal(2, updatedAccounts.Count);
        Assert.Equal(900m, updatedAccounts[0].AvailableBalance);
        Assert.Equal(100m, updatedAccounts[1].AvailableBalance);
        Assert.Equal(new[] { -100m, 90m }, activities.Select(activity => activity.Amount));
        Assert.Equal(new[] { "TransferOut", "TransferIn" }, activities.Select(activity => activity.ActivityType));
        auditService.Verify(
            x => x.LogUserActionAsync(
                It.Is<UserAuditEvent>(audit =>
                    audit.UserId == UserId
                    && audit.Action == "AccountTransferCompleted"
                    && audit.Outcome == AuditOutcome.Succeeded
                    && audit.EntityType == "AccountTransfer"
                    && audit.EntityId == activities[0].ReferenceId),
                It.IsAny<CancellationToken>()),
            Times.Once);
        unitOfWork.Verify(x => x.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    private static (
        AccountActivityService Service,
        Mock<IUnitOfWork> UnitOfWork,
        Mock<IAccountRepository> Accounts,
        Mock<IAccountActivityRepository> Activities,
        Mock<IAccountTransferRepository> Transfers,
        Mock<IExchangeService> Exchange,
        Mock<IAuditService> AuditService) CreateService()
    {
        var unitOfWork = new Mock<IUnitOfWork>();
        var accounts = new Mock<IAccountRepository>();
        var activities = new Mock<IAccountActivityRepository>();
        var transfers = new Mock<IAccountTransferRepository>();
        var exchange = new Mock<IExchangeService>();
        var auditService = new Mock<IAuditService>();

        unitOfWork.SetupGet(x => x.Accounts).Returns(accounts.Object);
        unitOfWork.SetupGet(x => x.AccountActivities).Returns(activities.Object);
        unitOfWork.SetupGet(x => x.AccountTransfers).Returns(transfers.Object);
        unitOfWork.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        unitOfWork.Setup(x => x.CommitAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        unitOfWork.Setup(x => x.RollbackAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        auditService.Setup(x => x.LogUserActionAsync(It.IsAny<UserAuditEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        return (
            new AccountActivityService(
                unitOfWork.Object,
                exchange.Object,
                auditService.Object,
                new FixedTimeProvider(Now),
                NullLogger<AccountActivityService>.Instance),
            unitOfWork,
            accounts,
            activities,
            transfers,
            exchange,
            auditService);
    }

    private static Account CreateAccount(Guid accountId, string currency, decimal balance) =>
        new(
            accountId,
            UserId,
            null,
            $"ACC-{accountId:N}",
            $"Test {currency} account",
            AccountType.Main,
            AccountPillar.General,
            AccountStatus.Active,
            currency,
            balance,
            0m,
            Now);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
