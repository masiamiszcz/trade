using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Services.Cfd;
using TradingPlatform.Data.UnitOfWork;

namespace TradingPlatform.Tests;

public sealed class CfdTradingServiceTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid AccountId = Guid.NewGuid();
    private static readonly Guid InstrumentId = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2026, 10, 31, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task OpenPositionAsync_ReservesMarginAndWritesOpenTransaction()
    {
        var (service, unitOfWork, accountRepository, cfdPositionRepository, cfdTransactionRepository, auditService) =
            CreateService();
        var account = CreateAccount(100m, 0m);
        var instrument = CreateInstrument();

        unitOfWork.Setup(x => x.Accounts.GetByIdAsync(AccountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(account);
        unitOfWork.Setup(x => x.Instruments.GetBySymbolAsync(
                "BTCUSDT", InstrumentType.Cfd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(instrument);
        unitOfWork.Setup(x => x.CfdInstrumentSpecifications.GetByInstrumentIdAsync(
                InstrumentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CfdInstrumentSpecification(InstrumentId, 1m, 1m, 20m, true));

        Account? updatedAccount = null;
        CfdPosition? addedPosition = null;
        CfdTransaction? addedTransaction = null;
        accountRepository.Setup(x => x.UpdateAsync(It.IsAny<Account>(), It.IsAny<CancellationToken>()))
            .Callback<Account, CancellationToken>((value, _) => updatedAccount = value)
            .Returns(Task.CompletedTask);
        cfdPositionRepository.Setup(x => x.AddAsync(It.IsAny<CfdPosition>(), It.IsAny<CancellationToken>()))
            .Callback<CfdPosition, CancellationToken>((value, _) => addedPosition = value)
            .Returns(Task.CompletedTask);
        cfdTransactionRepository.Setup(x => x.AddAsync(It.IsAny<CfdTransaction>(), It.IsAny<CancellationToken>()))
            .Callback<CfdTransaction, CancellationToken>((value, _) => addedTransaction = value)
            .Returns(Task.CompletedTask);

        var result = await service.OpenPositionAsync(
            UserId, AccountId, "BTCUSDT", CfdPositionDirection.Long, 0.1m, 10m, 100m);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Equal(99m, updatedAccount!.AvailableBalance);
        Assert.Equal(1m, updatedAccount.ReservedBalance);
        Assert.Equal(10m, addedPosition!.NotionalValue);
        Assert.Equal(1m, addedPosition.InitialMargin);
        Assert.Equal(CfdTransactionType.Open, addedTransaction!.Type);
        auditService.Verify(
            x => x.LogUserActionAsync(
                It.Is<UserAuditEvent>(audit =>
                    audit.UserId == UserId
                    && audit.Action == "CfdPositionOpened"
                    && audit.Outcome == AuditOutcome.Succeeded
                    && audit.EntityType == "CfdPosition"
                    && audit.EntityId == addedPosition.Id),
                It.IsAny<CancellationToken>()),
            Times.Once);
        unitOfWork.Verify(x => x.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OpenPositionAsync_RejectsStalePriceBeforeStartingTransaction()
    {
        var (service, unitOfWork, _, _, _, auditService) = CreateService(
            new MarketPriceSnapshot(100m, Now.AddSeconds(-11)));

        var result = await service.OpenPositionAsync(
            UserId, AccountId, "BTCUSDT", CfdPositionDirection.Long, 1m, 2m, 100m);

        Assert.False(result.IsSuccess);
        Assert.Equal("PriceStale", result.ErrorCode);
        auditService.Verify(
            x => x.LogUserActionAsync(
                It.Is<UserAuditEvent>(audit =>
                    audit.UserId == UserId
                    && audit.Action == "CfdPositionOpenFailed"
                    && audit.Outcome == AuditOutcome.Failed
                    && audit.ErrorCode == "PRICESTALE"),
                It.IsAny<CancellationToken>()),
            Times.Once);
        unitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ClosePositionAsync_ReleasesMarginAndAppliesShortProfit()
    {
        var (service, unitOfWork, accountRepository, cfdPositionRepository, cfdTransactionRepository, auditService) =
            CreateService(new MarketPriceSnapshot(90m, Now));
        var position = new CfdPosition(
            Guid.NewGuid(),
            UserId,
            AccountId,
            InstrumentId,
            "BTCUSDT",
            CfdPositionDirection.Short,
            CfdPositionStatus.Open,
            1m,
            1m,
            10m,
            100m,
            100m,
            10m,
            10m,
            "USDT",
            "USD",
            1m,
            Now.AddMinutes(-1),
            null,
            null,
            null);
        var account = CreateAccount(90m, 10m);

        unitOfWork.Setup(x => x.CfdPositions.GetByIdAsync(position.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(position);
        unitOfWork.Setup(x => x.Accounts.GetByIdAsync(AccountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(account);

        CfdPosition? updatedPosition = null;
        Account? updatedAccount = null;
        CfdTransaction? closeTransaction = null;
        cfdPositionRepository.Setup(x => x.UpdateAsync(It.IsAny<CfdPosition>(), It.IsAny<CancellationToken>()))
            .Callback<CfdPosition, CancellationToken>((value, _) => updatedPosition = value)
            .Returns(Task.CompletedTask);
        accountRepository.Setup(x => x.UpdateAsync(It.IsAny<Account>(), It.IsAny<CancellationToken>()))
            .Callback<Account, CancellationToken>((value, _) => updatedAccount = value)
            .Returns(Task.CompletedTask);
        cfdTransactionRepository.Setup(x => x.AddAsync(It.IsAny<CfdTransaction>(), It.IsAny<CancellationToken>()))
            .Callback<CfdTransaction, CancellationToken>((value, _) => closeTransaction = value)
            .Returns(Task.CompletedTask);

        var result = await service.ClosePositionAsync(UserId, AccountId, position.Id, 90m);

        Assert.True(result.IsSuccess);
        Assert.Equal(CfdPositionStatus.Closed, updatedPosition!.Status);
        Assert.Equal(10m, updatedPosition.RealizedPnl);
        Assert.Equal(110m, updatedAccount!.AvailableBalance);
        Assert.Equal(0m, updatedAccount.ReservedBalance);
        Assert.Equal(CfdTransactionType.Close, closeTransaction!.Type);
        Assert.Equal(10m, closeTransaction.RealizedPnl);
        auditService.Verify(
            x => x.LogUserActionAsync(
                It.Is<UserAuditEvent>(audit =>
                    audit.UserId == UserId
                    && audit.Action == "CfdPositionClosed"
                    && audit.Outcome == AuditOutcome.Succeeded
                    && audit.EntityType == "CfdPosition"
                    && audit.EntityId == position.Id),
                It.IsAny<CancellationToken>()),
            Times.Once);
        unitOfWork.Verify(x => x.CommitAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetTradingSpecificationAsync_ReturnsConfiguredLimitsAndAccountConversion()
    {
        var (service, unitOfWork, _, _, _, _) = CreateService();
        unitOfWork.Setup(x => x.Accounts.GetByIdAsync(AccountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateAccount(100m, 0m));
        unitOfWork.Setup(x => x.Instruments.GetBySymbolAsync(
                "BTCUSDT", InstrumentType.Cfd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateInstrument());
        unitOfWork.Setup(x => x.CfdInstrumentSpecifications.GetByInstrumentIdAsync(
                InstrumentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CfdInstrumentSpecification(InstrumentId, 0.1m, 2m, 15m, true));

        var result = await service.GetTradingSpecificationAsync(UserId, AccountId, "btcusdt");

        Assert.True(result.IsSuccess);
        Assert.Equal(new CfdTradingSpecificationDto(
            "BTCUSDT", "USDT", "USD", 0.1m, 2m, 15m, 1m), result.Data);
    }

    [Fact]
    public async Task GetTradingSpecificationAsync_RejectsDisabledTrading()
    {
        var (service, unitOfWork, _, _, _, _) = CreateService();
        unitOfWork.Setup(x => x.Accounts.GetByIdAsync(AccountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateAccount(100m, 0m));
        unitOfWork.Setup(x => x.Instruments.GetBySymbolAsync(
                "BTCUSDT", InstrumentType.Cfd, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateInstrument());
        unitOfWork.Setup(x => x.CfdInstrumentSpecifications.GetByInstrumentIdAsync(
                InstrumentId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CfdInstrumentSpecification(InstrumentId, 1m, 1m, 20m, false));

        var result = await service.GetTradingSpecificationAsync(UserId, AccountId, "BTCUSDT");

        Assert.False(result.IsSuccess);
        Assert.Equal("TradingNotConfigured", result.ErrorCode);
    }

    [Fact]
    public async Task ClosePositionAsync_LimitsLossToReservedMargin()
    {
        var (service, unitOfWork, accountRepository, cfdPositionRepository, _, _) =
            CreateService(new MarketPriceSnapshot(80m, Now));
        var position = new CfdPosition(
            Guid.NewGuid(),
            UserId,
            AccountId,
            InstrumentId,
            "BTCUSDT",
            CfdPositionDirection.Long,
            CfdPositionStatus.Open,
            1m,
            1m,
            10m,
            100m,
            100m,
            10m,
            10m,
            "USDT",
            "USD",
            1m,
            Now.AddMinutes(-1),
            null,
            null,
            null);
        unitOfWork.Setup(x => x.CfdPositions.GetByIdAsync(position.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(position);
        unitOfWork.Setup(x => x.Accounts.GetByIdAsync(AccountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateAccount(0m, 10m));

        Account? updatedAccount = null;
        CfdPosition? updatedPosition = null;
        accountRepository.Setup(x => x.UpdateAsync(It.IsAny<Account>(), It.IsAny<CancellationToken>()))
            .Callback<Account, CancellationToken>((value, _) => updatedAccount = value)
            .Returns(Task.CompletedTask);
        cfdPositionRepository.Setup(x => x.UpdateAsync(It.IsAny<CfdPosition>(), It.IsAny<CancellationToken>()))
            .Callback<CfdPosition, CancellationToken>((value, _) => updatedPosition = value)
            .Returns(Task.CompletedTask);

        var result = await service.ClosePositionAsync(UserId, AccountId, position.Id, 80m);

        Assert.True(result.IsSuccess);
        Assert.Equal(-10m, updatedPosition!.RealizedPnl);
        Assert.Equal(0m, updatedAccount!.AvailableBalance);
        Assert.Equal(0m, updatedAccount.ReservedBalance);
    }

    private static (
        CfdTradingService Service,
        Mock<IUnitOfWork> UnitOfWork,
        Mock<IAccountRepository> AccountRepository,
        Mock<ICfdPositionRepository> CfdPositionRepository,
        Mock<ICfdTransactionRepository> CfdTransactionRepository,
        Mock<IAuditService> AuditService)
        CreateService(MarketPriceSnapshot? snapshot = null)
    {
        var unitOfWork = new Mock<IUnitOfWork>();
        var accounts = new Mock<IAccountRepository>();
        var positions = new Mock<ICfdPositionRepository>();
        var transactions = new Mock<ICfdTransactionRepository>();
        var activities = new Mock<IAccountActivityRepository>();
        var specifications = new Mock<ICfdInstrumentSpecificationRepository>();
        var instruments = new Mock<IInstrumentRepository>();
        var marketData = new Mock<IBinanceWebSocketService>();
        var exchange = new Mock<IExchangeService>();
        var timeProvider = new FixedTimeProvider(Now);
        var auditService = new Mock<IAuditService>();

        unitOfWork.SetupGet(x => x.Accounts).Returns(accounts.Object);
        unitOfWork.SetupGet(x => x.CfdPositions).Returns(positions.Object);
        unitOfWork.SetupGet(x => x.CfdTransactions).Returns(transactions.Object);
        unitOfWork.SetupGet(x => x.AccountActivities).Returns(activities.Object);
        activities.Setup(x => x.AddAsync(It.IsAny<AccountActivity>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        unitOfWork.SetupGet(x => x.CfdInstrumentSpecifications).Returns(specifications.Object);
        unitOfWork.SetupGet(x => x.Instruments).Returns(instruments.Object);
        unitOfWork.Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        unitOfWork.Setup(x => x.CommitAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        unitOfWork.Setup(x => x.RollbackAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        auditService.Setup(x => x.LogUserActionAsync(It.IsAny<UserAuditEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        marketData.Setup(x => x.GetLatestPriceSnapshotAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshot ?? new MarketPriceSnapshot(100m, Now));
        exchange.Setup(x => x.ConvertCurrencyAsync("USDT", "USD", 1m))
            .ReturnsAsync(1m);

        return (
            new CfdTradingService(
                unitOfWork.Object,
                marketData.Object,
                exchange.Object,
                auditService.Object,
                timeProvider,
                NullLogger<CfdTradingService>.Instance),
            unitOfWork,
            accounts,
            positions,
            transactions,
            auditService);
    }

    private static Account CreateAccount(decimal available, decimal reserved) =>
        new(
            AccountId,
            UserId,
            null,
            "ACC-TEST",
            "Test account",
            AccountType.Main,
            AccountPillar.General,
            AccountStatus.Active,
            "USD",
            available,
            reserved,
            Now);

    private static Instrument CreateInstrument() =>
        new(
            InstrumentId,
            "BTCUSDT",
            "Bitcoin CFD",
            string.Empty,
            InstrumentType.Cfd,
            AccountPillar.Cfd,
            "BTC",
            "USDT",
            InstrumentStatus.Approved,
            false,
            Guid.Empty,
            Now);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
