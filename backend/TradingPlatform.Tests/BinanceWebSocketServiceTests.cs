using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.Repositories;
using TradingPlatform.Data.Services.Market;

namespace TradingPlatform.Tests;

public sealed class BinanceWebSocketServiceTests
{
    [Fact]
    public async Task StartAsync_WhenWebSocketIsDisabled_DoesNotWaitForStartupLoad()
    {
        var channel = Channel.CreateUnbounded<Trade>();
        var marketProcessor = new MarketProcessingService(
            channel,
            NullLogger<MarketProcessingService>.Instance,
            Mock.Of<ICandleRepository>(),
            Mock.Of<IPriceUpdatePublisher>(),
            Mock.Of<IActiveCandleSubscriptionRegistry>());
        var startupLoadCoordinator = new Mock<IStartupLoadCoordinator>();
        var service = new BinanceWebSocketService(
            NullLogger<BinanceWebSocketService>.Instance,
            marketProcessor,
            channel,
            Options.Create(new BinanceSettings { WebSocketEnabled = false }),
            startupLoadCoordinator.Object);

        Assert.False(service.IsConnected);
        await service.StartAsync(CancellationToken.None);

        Assert.False(service.IsConnected);
        startupLoadCoordinator.Verify(
            coordinator => coordinator.WaitForReadyAsync(It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
