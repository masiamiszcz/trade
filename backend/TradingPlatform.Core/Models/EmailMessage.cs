namespace TradingPlatform.Core.Models;

public sealed record EmailMessage(
    string To,
    string Subject,
    string TextBody,
    string HtmlBody);
