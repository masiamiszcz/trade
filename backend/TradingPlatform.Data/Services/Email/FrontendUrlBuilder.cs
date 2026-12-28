using System.Net;

namespace TradingPlatform.Data.Services.Email;

internal static class FrontendUrlBuilder
{
    public static string Build(string baseUrl, string path, string parameterName, string value)
    {
        var builder = CreateBuilder(baseUrl, path);
        builder.Query = $"{Uri.EscapeDataString(parameterName)}={Uri.EscapeDataString(value)}";
        return builder.Uri.ToString();
    }

    public static string BuildWithFragment(string baseUrl, string path, string parameterName, string value)
    {
        var builder = CreateBuilder(baseUrl, path);
        builder.Fragment = $"{Uri.EscapeDataString(parameterName)}={Uri.EscapeDataString(value)}";
        return builder.Uri.ToString();
    }

    private static UriBuilder CreateBuilder(string baseUrl, string path)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps) ||
            !string.IsNullOrEmpty(baseUri.Query) ||
            !string.IsNullOrEmpty(baseUri.Fragment))
        {
            throw new InvalidOperationException(
                "Frontend:BaseUrl must be an absolute HTTP or HTTPS URL without a query or fragment.");
        }

        if (baseUri.Scheme == Uri.UriSchemeHttp &&
            !string.Equals(baseUri.Host, "localhost", StringComparison.OrdinalIgnoreCase) &&
            !(IPAddress.TryParse(baseUri.Host, out var address) && IPAddress.IsLoopback(address)))
        {
            throw new InvalidOperationException(
                "Frontend:BaseUrl must use HTTPS except for a local development address.");
        }

        return new UriBuilder(new Uri(baseUri.ToString().TrimEnd('/') + path));
    }
}
