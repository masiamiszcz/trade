namespace TradingPlatform.Core.Models;

public sealed record CurrencyConversionQuote(
    string FromCurrency,
    string ToCurrency,
    decimal Rate,
    decimal ConvertedAmount);
