using TradingPlatform.Core.Dtos;

namespace TradingPlatform.Core.Interfaces;

public interface IAccountActivityService
{
    Task<Result<PaginatedResult<AccountActivityDto>>> GetHistoryAsync(
        Guid userId,
        int limit,
        int offset,
        Guid? accountId,
        CancellationToken cancellationToken = default);

    Task<Result<AccountActivityDto>> DepositAsync(
        Guid userId,
        Guid accountId,
        decimal amount,
        string? description,
        CancellationToken cancellationToken = default);

    Task<Result<AccountActivityDto>> WithdrawAsync(
        Guid userId,
        Guid accountId,
        decimal amount,
        string? description,
        CancellationToken cancellationToken = default);

    Task<Result<AccountTransferQuoteDto>> GetTransferQuoteAsync(
        Guid userId,
        Guid fromAccountId,
        Guid toAccountId,
        decimal amount,
        CancellationToken cancellationToken = default);

    Task<Result<AccountTransferResultDto>> TransferAsync(
        Guid userId,
        AccountTransferRequestDto request,
        CancellationToken cancellationToken = default);
}
