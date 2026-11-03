namespace TradingPlatform.Core.Models;

public sealed record MarketPriceSnapshot(decimal Price, DateTimeOffset ObservedAtUtc);
