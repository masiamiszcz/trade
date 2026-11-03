using TradingPlatform.Core.Interfaces;
using TradingPlatform.Data.Repositories;

namespace TradingPlatform.Data.Services;

/// <summary>
/// Service for converting amounts between different currencies
/// Uses exchange rates from database with configurable margin
/// </summary>
public class ExchangeService : IExchangeService
{
    private readonly IExchangeRateRepository _exchangeRateRepository;
    
    /// <summary>
    /// Exchange margin multiplier (e.g., 1.0 = no margin, 1.05 = 5% margin)
    /// Can be modified in future for dynamic margin configuration
    /// </summary>
    private const decimal ExchangeMargin = 1m;

    public ExchangeService(IExchangeRateRepository exchangeRateRepository)
    {
        _exchangeRateRepository = exchangeRateRepository;
    }

    public async Task<decimal> ConvertCurrencyAsync(string fromCurrency, string toCurrency, decimal amount)
    {
        var quote = await GetQuoteAsync(fromCurrency, toCurrency, amount);
        return quote.ConvertedAmount;
    }

    public async Task<TradingPlatform.Core.Models.CurrencyConversionQuote> GetQuoteAsync(
        string fromCurrency,
        string toCurrency,
        decimal amount,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var from = fromCurrency.Trim().ToUpperInvariant();
        var to = toCurrency.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
            throw new ArgumentException("Both currencies are required.");

        var rate = await GetRateAsync(from, to);
        return new TradingPlatform.Core.Models.CurrencyConversionQuote(
            from,
            to,
            rate * ExchangeMargin,
            amount * rate * ExchangeMargin);
    }

    private async Task<decimal> GetRateAsync(string fromCurrency, string toCurrency)
    {
        if (fromCurrency == toCurrency)
            return 1m;

        var directRate = await _exchangeRateRepository.GetLatestAsync(fromCurrency, toCurrency);
        if (directRate is not null && directRate.Rate > 0m)
            return directRate.Rate;

        var reverseRate = await _exchangeRateRepository.GetLatestAsync(toCurrency, fromCurrency);
        if (reverseRate is not null && reverseRate.Rate > 0m)
            return 1m / reverseRate.Rate;

        if (fromCurrency != "PLN" && toCurrency != "PLN")
        {
            var sourceToPln = await GetRateAsync(fromCurrency, "PLN");
            var plnToTarget = await GetRateAsync("PLN", toCurrency);
            return sourceToPln * plnToTarget;
        }

        throw new InvalidOperationException(
            $"No exchange rate found for conversion from {fromCurrency} to {toCurrency}.");
    }
}
