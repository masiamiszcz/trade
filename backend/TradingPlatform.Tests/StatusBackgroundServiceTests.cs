`using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Data.Services;

namespace TradingPlatform.Tests;

public sealed class StatusBackgroundServiceTests
{
    [Fact]
    public async Task ExecuteAsync_RunsAnImmediateCleanupUsingUtcTime()
    {
        var now = new DateTimeOffset(2026, 12, 27, 18, 0, 0, TimeSpan.Zero);
        var cleanupTime = new TaskCompletionSource<DateTimeOffset>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var userRepository = new Mock<IUserRepository>();
        userRepository
            .Setup(repository => repository.UnblockExpiredUsersAsync(
                It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback<DateTimeOffset, CancellationToken>((time, _) => cleanupTime.TrySetResult(time))
            .ReturnsAsync(1);

        var services = new ServiceCollection();
        services.AddScoped(_ => userRepository.Object);
        using var provider = services.BuildServiceProvider();
        var service = new StatusBackgroundService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new FixedTimeProvider(now),
            NullLogger<StatusBackgroundService>.Instance);

        await service.StartAsync(CancellationToken.None);
        var observedTime = await cleanupTime.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(now, observedTime);
        userRepository.Verify(
            repository => repository.UnblockExpiredUsersAsync(
                now,
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
