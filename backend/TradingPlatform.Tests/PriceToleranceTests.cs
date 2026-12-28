using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Services;
using TradingPlatform.Data.UnitOfWork;
using Xunit;

namespace TradingPlatform.Tests;

public class PriceToleranceTests
{
    private static readonly Guid AccountId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private const string Symbol = "BTCUSDT";
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ExecuteBuyAsync_AllowsPriceWithinTolerance()
    {
        var (service, unitOfWork) = CreateService(100.005m);

        var result = await service.ExecuteBuyAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None);

        Assert.Equal("AccountNotFound", result.ErrorCode);
        unitOfWork.Verify(
            x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteBuyAsync_AllowsPriceAtToleranceBoundary()
    {
        var (service, unitOfWork) = CreateService(100m);

        var result = await service.ExecuteBuyAsync(AccountId, Symbol, 1m, 99.99m, 1m, CancellationToken.None);

        Assert.Equal("AccountNotFound", result.ErrorCode);
        unitOfWork.Verify(
            x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteBuyAsync_RejectsPriceBeyondToleranceBeforeTransaction()
    {
        var (service, unitOfWork) = CreateService(100.02m);

        var result = await service.ExecuteBuyAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None);

        Assert.Equal("PriceTolerance", result.ErrorCode);
        unitOfWork.Verify(
            x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task ExecuteBuyAsync_UsesConfiguredPriceTolerance()
    {
        var (service, unitOfWork) = CreateService(100.05m, "0.001");

        var result = await service.ExecuteBuyAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None);

        Assert.Equal("AccountNotFound", result.ErrorCode);
        unitOfWork.Verify(
            x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteBuyAsync_ReportsConfiguredPriceTolerance()
    {
        var (service, _) = CreateService(100.2m, "0.001");

        var result = await service.ExecuteBuyAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None);

        Assert.Equal("PriceTolerance", result.ErrorCode);
        Assert.Contains("0.1%", result.ErrorMessage);
    }

    [Fact]
    public async Task ExecuteSellAsync_AllowsPriceWithinTolerance()
    {
        var (service, unitOfWork) = CreateService(100.005m);

        var result = await service.ExecuteSellAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None);

        Assert.Equal("AccountNotFound", result.ErrorCode);
        unitOfWork.Verify(
            x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ExecuteSellAsync_RejectsPriceBeyondToleranceBeforeTransaction()
    {
        var (service, unitOfWork) = CreateService(100.02m);

        var result = await service.ExecuteSellAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None);

        Assert.Equal("PriceTolerance", result.ErrorCode);
        unitOfWork.Verify(
            x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Theory]
    [InlineData(true, "CryptoPurchaseFailed")]
    [InlineData(false, "CryptoSaleFailed")]
    public async Task ExecuteTradeAsync_RecordsPriceToleranceRejection(bool isBuy, string expectedAction)
    {
        var auditService = new Mock<IAuditService>();
        var (service, unitOfWork) = CreateService(
            100.02m,
            includeAuditAccount: true,
            auditService: auditService);

        var result = isBuy
            ? await service.ExecuteBuyAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None)
            : await service.ExecuteSellAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None);

        Assert.Equal("PriceTolerance", result.ErrorCode);
        auditService.Verify(
            x => x.LogUserActionAsync(
                It.Is<UserAuditEvent>(audit =>
                    audit.UserId == UserId
                    && audit.Action == expectedAction
                    && audit.Outcome == AuditOutcome.Failed
                    && audit.EntityType == "CryptoTransaction"
                    && audit.ErrorCode == "PRICE_TOLERANCE"),
                It.IsAny<CancellationToken>()),
            Times.Once);
        unitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteTradeAsync_RejectsStaleSnapshotBeforeTransaction(bool isBuy)
    {
        var (service, unitOfWork) = CreateService(
            100m,
            snapshotObservedAt: Now.AddSeconds(-11));

        var result = isBuy
            ? await service.ExecuteBuyAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None)
            : await service.ExecuteSellAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("PriceStale", result.ErrorCode);
        unitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteTradeAsync_RejectsFutureSnapshotBeforeTransaction(bool isBuy)
    {
        var (service, unitOfWork) = CreateService(
            100m,
            snapshotObservedAt: Now.AddSeconds(1));

        var result = isBuy
            ? await service.ExecuteBuyAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None)
            : await service.ExecuteSellAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("PriceStale", result.ErrorCode);
        unitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteTradeAsync_AllowsSnapshotAtMaximumAge(bool isBuy)
    {
        var (service, unitOfWork) = CreateService(
            100m,
            snapshotObservedAt: Now.AddSeconds(-10));

        var result = isBuy
            ? await service.ExecuteBuyAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None)
            : await service.ExecuteSellAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None);

        Assert.Equal("AccountNotFound", result.ErrorCode);
        unitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteTradeAsync_RejectsMissingSnapshotBeforeTransaction(bool isBuy)
    {
        var (service, unitOfWork) = CreateService(100m, includeSnapshot: false);

        var result = isBuy
            ? await service.ExecuteBuyAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None)
            : await service.ExecuteSellAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("PriceUnavailable", result.ErrorCode);
        unitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteTradeAsync_RejectsDisconnectedFeedBeforeTransaction(bool isBuy)
    {
        var (service, unitOfWork) = CreateService(100m, isConnected: false);

        var result = isBuy
            ? await service.ExecuteBuyAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None)
            : await service.ExecuteSellAsync(AccountId, Symbol, 1m, 100m, 1m, CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Equal("PriceUnavailable", result.ErrorCode);
        unitOfWork.Verify(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-number")]
    [InlineData("0")]
    [InlineData("-10")]
    public void Constructor_RejectsMissingOrInvalidMaximumPriceAge(string? maxPriceAgeSeconds)
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            CreateService(100m, maxPriceAgeSeconds: maxPriceAgeSeconds));

        Assert.Contains("CryptoTrading:MaxPriceAgeSeconds", exception.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-number")]
    [InlineData("0")]
    [InlineData("-0.0001")]
    [InlineData("1.01")]
    public void Constructor_RejectsMissingOrInvalidPriceTolerance(string? tolerance)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => CreateService(100m, tolerance));

        Assert.Contains("CryptoTrading:PriceTolerance", exception.Message);
    }

    private static (PortfolioTransactionService Service, Mock<IUnitOfWork> UnitOfWork)
        CreateService(
            decimal executionPrice,
            string? tolerance = "0.0001",
            string? maxPriceAgeSeconds = "10",
            DateTimeOffset? snapshotObservedAt = null,
            bool isConnected = true,
            bool includeSnapshot = true,
            bool includeAuditAccount = false,
            Mock<IAuditService>? auditService = null)
    {
        var accountRepository = new Mock<IAccountRepository>();
        accountRepository
            .Setup(x => x.GetByIdAsync(AccountId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(includeAuditAccount ? CreateAccount() : null);

        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork.SetupGet(x => x.Accounts).Returns(accountRepository.Object);
        unitOfWork
            .Setup(x => x.BeginTransactionAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        unitOfWork
            .Setup(x => x.RollbackAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var priceService = new Mock<IBinanceWebSocketService>();
        priceService.SetupGet(x => x.IsConnected).Returns(isConnected);
        if (includeSnapshot)
        {
            priceService
                .Setup(x => x.GetLatestPriceSnapshotAsync(Symbol, It.IsAny<CancellationToken>()))
                .ReturnsAsync(new MarketPriceSnapshot(executionPrice, snapshotObservedAt ?? Now));
        }
        else
        {
            priceService
                .Setup(x => x.GetLatestPriceSnapshotAsync(Symbol, It.IsAny<CancellationToken>()))
                .ReturnsAsync((MarketPriceSnapshot?)null);
        }

        var settings = new Dictionary<string, string?>();
        if (tolerance is not null)
            settings["CryptoTrading:PriceTolerance"] = tolerance;
        if (maxPriceAgeSeconds is not null)
            settings["CryptoTrading:MaxPriceAgeSeconds"] = maxPriceAgeSeconds;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();

        var service = new PortfolioTransactionService(
            unitOfWork.Object,
            priceService.Object,
            Mock.Of<IExchangeService>(),
            auditService?.Object ?? Mock.Of<IAuditService>(),
            NullLogger<PortfolioTransactionService>.Instance,
            configuration,
            new FixedTimeProvider(Now));

        return (service, unitOfWork);
    }

    private static Account CreateAccount() =>
        new(
            AccountId,
            UserId,
            null,
            "ACC-CRYPTO-AUDIT",
            "Crypto audit test account",
            AccountType.Main,
            AccountPillar.General,
            AccountStatus.Active,
            "USD",
            100m,
            0m,
            Now);

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
