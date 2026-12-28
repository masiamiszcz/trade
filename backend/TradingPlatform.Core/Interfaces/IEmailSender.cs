using TradingPlatform.Core.Models;

namespace TradingPlatform.Core.Interfaces;

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
