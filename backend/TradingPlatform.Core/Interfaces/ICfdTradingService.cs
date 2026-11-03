using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;

namespace TradingPlatform.Core.Interfaces;

public interface ICfdTradingService
{
    Task<Result<CfdTradingSpecificationDto>> GetTradingSpecificationAsync(
        Guid userId,
        Guid accountId,
        string symbol,
        CancellationToken cancellationToken = default);

    Task<Result<CfdPositionDto>> GetPositionAsync(
        Guid userId,
        Guid accountId,
        Guid positionId,
        CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<CfdPositionDto>>> GetPositionsAsync(
        Guid userId,
        Guid accountId,
        bool openOnly,
        CancellationToken cancellationToken = default);

    Task<Result<PaginatedResult<CfdTransactionDto>>> GetTransactionsAsync(
        Guid userId,
        Guid accountId,
        int limit,
        int offset,
        CancellationToken cancellationToken = default);

    Task<Result<CfdPositionDto>> OpenPositionAsync(
        Guid userId,
        Guid accountId,
        string symbol,
        CfdPositionDirection direction,
        decimal quantity,
        decimal leverage,
        decimal requestedPrice,
        CancellationToken cancellationToken = default);

    Task<Result<CfdPositionDto>> ClosePositionAsync(
        Guid userId,
        Guid accountId,
        Guid positionId,
        decimal requestedPrice,
        CancellationToken cancellationToken = default);
}
