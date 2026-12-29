using Microsoft.Extensions.Configuration;
using Moq;
using TradingPlatform.Core.Entities;
using TradingPlatform.Data.Repositories;
using TradingPlatform.Data.Services;

namespace TradingPlatform.Tests;

public sealed class ExchangeServiceMappingTests
{
    [Fact]
    public async Task ConvertCurrencyAsync_MapsUsdtToUsdBeforeFindingRate()
    {
        var repository = new Mock<IExchangeRateRepository>();
        repository
            .Setup(x => x.GetLatestAsync("USD", "PLN"))
            .ReturnsAsync(new ExchangeRateEntity
            {
                Id = Guid.NewGuid(),
                BaseCurrency = "USD",
                QuoteCurrency = "PLN",
                Rate = 4m,
                Timestamp = DateTime.UtcNow
            });
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CurrencyMappings:USDT"] = "USD"
            })
            .Build();
        var service = new ExchangeService(repository.Object, configuration);

        var converted = await service.ConvertCurrencyAsync("USDT", "PLN", 10m);

        Assert.Equal(40m, converted);
        repository.Verify(x => x.GetLatestAsync("USD", "PLN"), Times.Once);
    }

    [Fact]
    public async Task ConvertCurrencyAsync_UsesReverseMappedUsdRate()
    {
        var repository = new Mock<IExchangeRateRepository>();
        repository
            .Setup(x => x.GetLatestAsync("USD", "PLN"))
            .ReturnsAsync((ExchangeRateEntity?)null);
        repository
            .Setup(x => x.GetLatestAsync("PLN", "USD"))
            .ReturnsAsync(new ExchangeRateEntity
            {
                Id = Guid.NewGuid(),
                BaseCurrency = "PLN",
                QuoteCurrency = "USD",
                Rate = 0.25m,
                Timestamp = DateTime.UtcNow
            });
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CurrencyMappings:USDT"] = "USD"
            })
            .Build();
        var service = new ExchangeService(repository.Object, configuration);

        var converted = await service.ConvertCurrencyAsync("USDT", "PLN", 10m);

        Assert.Equal(40m, converted);
    }
}
