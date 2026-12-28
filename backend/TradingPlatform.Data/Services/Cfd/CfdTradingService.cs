using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.UnitOfWork;

namespace TradingPlatform.Data.Services.Cfd;

public sealed class CfdTradingService : ICfdTradingService
{
    private static readonly TimeSpan MaximumPriceAge = TimeSpan.FromSeconds(10);
    private const decimal MaximumPriceDeviationPercent = 1m;
    private const int AccountCurrencyPrecision = 2;
    private const int FinancialValuePrecision = 8;

    private readonly IUnitOfWork _unitOfWork;
    private readonly IBinanceWebSocketService _marketData;
    private readonly IExchangeService _exchangeService;
    private readonly IAuditService _auditService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<CfdTradingService> _logger;

    public CfdTradingService(
        IUnitOfWork unitOfWork,
        IBinanceWebSocketService marketData,
        IExchangeService exchangeService,
        IAuditService auditService,
        TimeProvider timeProvider,
        ILogger<CfdTradingService> logger)
    {
        _unitOfWork = unitOfWork;
        _marketData = marketData;
        _exchangeService = exchangeService;
        _auditService = auditService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<Result<CfdTradingSpecificationDto>> GetTradingSpecificationAsync(
        Guid userId,
        Guid accountId,
        string symbol,
        CancellationToken cancellationToken = default)
    {
        var account = await _unitOfWork.Accounts.GetByIdAsync(accountId, cancellationToken);
        if (account is null || account.UserId != userId)
            return Result<CfdTradingSpecificationDto>.Failure("AccountNotFound", "Account was not found for this user.");
        if (account.Status != AccountStatus.Active)
            return Result<CfdTradingSpecificationDto>.Failure("AccountInactive", "Account is not active.");

        var instrument = await _unitOfWork.Instruments.GetBySymbolAsync(
            symbol.Trim().ToUpperInvariant(),
            InstrumentType.Cfd,
            cancellationToken);
        if (instrument is null)
            return Result<CfdTradingSpecificationDto>.Failure("InstrumentNotFound", "CFD instrument was not found.");
        if (instrument.Status != InstrumentStatus.Approved || instrument.IsBlocked)
            return Result<CfdTradingSpecificationDto>.Failure("InstrumentUnavailable", "CFD instrument is not available for trading.");
        if (!TryResolveMarketSymbol(instrument.Symbol, out _))
            return Result<CfdTradingSpecificationDto>.Failure("MarketDataUnavailable", "No market data feed is configured for this CFD instrument.");

        var specification = await _unitOfWork.CfdInstrumentSpecifications
            .GetByInstrumentIdAsync(instrument.Id, cancellationToken);
        if (specification is null || !specification.IsTradingEnabled ||
            specification.ContractSize <= 0 ||
            specification.MinimumLeverage < 1 ||
            specification.MaximumLeverage < specification.MinimumLeverage)
            return Result<CfdTradingSpecificationDto>.Failure(
                "TradingNotConfigured",
                "CFD trading is not configured for this instrument.");

        var conversion = await GetConversionRateAsync(instrument.QuoteCurrency, account.Currency, cancellationToken);
        if (!conversion.IsSuccess)
            return Result<CfdTradingSpecificationDto>.Failure(conversion.ErrorCode!, conversion.ErrorMessage!);

        return Result<CfdTradingSpecificationDto>.Success(new CfdTradingSpecificationDto(
            instrument.Symbol,
            instrument.QuoteCurrency,
            account.Currency,
            specification.ContractSize,
            specification.MinimumLeverage,
            specification.MaximumLeverage,
            conversion.Data));
    }

    public async Task<Result<CfdPositionDto>> GetPositionAsync(
        Guid userId,
        Guid accountId,
        Guid positionId,
        CancellationToken cancellationToken = default)
    {
        var position = await _unitOfWork.CfdPositions.GetByIdAsync(positionId, cancellationToken);
        if (position is null || position.UserId != userId || position.AccountId != accountId)
            return Failure("PositionNotFound", "Position was not found for this account.");

        return Result<CfdPositionDto>.Success(MapToDto(position));
    }

    public async Task<Result<IReadOnlyList<CfdPositionDto>>> GetPositionsAsync(
        Guid userId,
        Guid accountId,
        bool openOnly,
        CancellationToken cancellationToken = default)
    {
        var status = openOnly ? CfdPositionStatus.Open : (CfdPositionStatus?)null;
        var positions = await _unitOfWork.CfdPositions.GetByAccountAsync(accountId, status, cancellationToken);
        var ownedPositions = positions
            .Where(position => position.UserId == userId)
            .Select(MapToDto)
            .ToArray();

        return Result<IReadOnlyList<CfdPositionDto>>.Success(ownedPositions);
    }

    public async Task<Result<PaginatedResult<CfdTransactionDto>>> GetTransactionsAsync(
        Guid userId,
        Guid accountId,
        int limit,
        int offset,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 500 || offset < 0)
            return Result<PaginatedResult<CfdTransactionDto>>.Failure(
                "InvalidPagination",
                "Limit must be between 1 and 500 and offset must be non-negative.");

        var transactions = await _unitOfWork.CfdTransactions.GetByAccountAsync(
            accountId, limit, offset, cancellationToken);
        var ownedTransactions = transactions
            .Where(transaction => transaction.UserId == userId)
            .Select(MapToTransactionDto)
            .ToArray();
        var total = await _unitOfWork.CfdTransactions.GetCountByAccountAsync(accountId, cancellationToken);

        return Result<PaginatedResult<CfdTransactionDto>>.Success(
            new PaginatedResult<CfdTransactionDto>(ownedTransactions, total, limit, offset));
    }

    public async Task<Result<CfdPositionDto>> OpenPositionAsync(
        Guid userId,
        Guid accountId,
        string symbol,
        CfdPositionDirection direction,
        decimal quantity,
        decimal leverage,
        decimal requestedPrice,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || accountId == Guid.Empty)
            return await FailAsync(userId, "CfdPositionOpenFailed", "InvalidIdentity", "A valid user and account are required.", null, cancellationToken);
        if (string.IsNullOrWhiteSpace(symbol))
            return await FailAsync(userId, "CfdPositionOpenFailed", "InvalidSymbol", "Instrument symbol is required.", null, cancellationToken);
        if (!Enum.IsDefined(direction))
            return await FailAsync(userId, "CfdPositionOpenFailed", "InvalidDirection", "Position direction must be Long or Short.", null, cancellationToken);
        if (quantity <= 0)
            return await FailAsync(userId, "CfdPositionOpenFailed", "InvalidQuantity", "Quantity must be greater than zero.", null, cancellationToken);
        if (leverage < 1)
            return await FailAsync(userId, "CfdPositionOpenFailed", "InvalidLeverage", "Leverage must be at least 1.", null, cancellationToken);
        if (requestedPrice <= 0)
            return await FailAsync(userId, "CfdPositionOpenFailed", "InvalidPrice", "Requested price must be greater than zero.", null, cancellationToken);

        if (!TryResolveMarketSymbol(symbol, out var marketSymbol))
            return await FailAsync(userId, "CfdPositionOpenFailed", "MarketDataUnavailable", "No market data feed is configured for this CFD instrument.", null, cancellationToken);

        var priceResult = await GetExecutionPriceAsync(marketSymbol, requestedPrice, cancellationToken);
        if (!priceResult.IsSuccess)
            return await FailAsync(userId, "CfdPositionOpenFailed", priceResult.ErrorCode!, priceResult.ErrorMessage!, null, cancellationToken);

        try
        {
            await _unitOfWork.BeginTransactionAsync(cancellationToken);
            var account = await _unitOfWork.Accounts.GetByIdAsync(accountId, cancellationToken);
            if (account is null || account.UserId != userId)
                return await RollbackFailureAsync(userId, "CfdPositionOpenFailed", "AccountNotFound", "Account was not found for this user.", null, cancellationToken);
            if (account.Status != AccountStatus.Active)
                return await RollbackFailureAsync(userId, "CfdPositionOpenFailed", "AccountInactive", "Account is not active.", null, cancellationToken);

            var instrument = await _unitOfWork.Instruments.GetBySymbolAsync(
                symbol.Trim(),
                InstrumentType.Cfd,
                cancellationToken);
            if (instrument is null)
                return await RollbackFailureAsync(userId, "CfdPositionOpenFailed", "InstrumentNotFound", "CFD instrument was not found.", null, cancellationToken);
            if (instrument.Status != InstrumentStatus.Approved || instrument.IsBlocked)
                return await RollbackFailureAsync(userId, "CfdPositionOpenFailed", "InstrumentUnavailable", "CFD instrument is not available for trading.", null, cancellationToken);

            var specification = await _unitOfWork.CfdInstrumentSpecifications
                .GetByInstrumentIdAsync(instrument.Id, cancellationToken);
            if (specification is null || !specification.IsTradingEnabled)
                return await RollbackFailureAsync(userId, "CfdPositionOpenFailed", "TradingNotConfigured", "CFD trading is not configured for this instrument.", null, cancellationToken);
            if (specification.ContractSize <= 0 ||
                specification.MinimumLeverage < 1 ||
                specification.MaximumLeverage < specification.MinimumLeverage ||
                leverage < specification.MinimumLeverage ||
                leverage > specification.MaximumLeverage)
                return await RollbackFailureAsync(userId, "CfdPositionOpenFailed", "InvalidLeverage", "Requested leverage is outside the configured instrument limits.", null, cancellationToken);

            var exchangeRate = await GetConversionRateAsync(instrument.QuoteCurrency, account.Currency, cancellationToken);
            if (!exchangeRate.IsSuccess)
                return await RollbackFailureAsync(userId, "CfdPositionOpenFailed", exchangeRate.ErrorCode!, exchangeRate.ErrorMessage!, null, cancellationToken);

            var executionPrice = priceResult.Data!.Price;
            
            var quoteNotional = RoundFinancialValue(quantity * specification.ContractSize * executionPrice);
            var accountNotional = RoundFinancialValue(quoteNotional * exchangeRate.Data);
            var margin = decimal.Round(accountNotional / leverage, AccountCurrencyPrecision, MidpointRounding.AwayFromZero);

            if (margin <= 0)
                return await RollbackFailureAsync(userId, "CfdPositionOpenFailed", "InvalidMargin", 
                "Calculated margin must be greater than zero.", null, cancellationToken);
            if (account.AvailableBalance < margin)
                return await RollbackFailureAsync(userId, "CfdPositionOpenFailed", "InsufficientFunds", 
                "Available balance is insufficient for the required margin.", null, cancellationToken);

            var now = _timeProvider.GetUtcNow();
            var position = new CfdPosition(
                Guid.NewGuid(),
                userId,
                accountId,
                instrument.Id,
                instrument.Symbol,
                direction,
                CfdPositionStatus.Open,
                quantity,
                specification.ContractSize,
                leverage,
                executionPrice,
                accountNotional,
                margin,
                margin,
                instrument.QuoteCurrency,
                account.Currency,
                exchangeRate.Data,
                now,
                null,
                null,
                null);

            await _unitOfWork.CfdPositions.AddAsync(position, cancellationToken);
            var transaction = CreateTransaction(
                position,
                CfdTransactionType.Open,
                executionPrice,
                margin,
                0m,
                instrument.QuoteCurrency,
                account.Currency,
                exchangeRate.Data,
                now);
            await _unitOfWork.CfdTransactions.AddAsync(transaction, cancellationToken);
            var availableBalance = account.AvailableBalance - margin;
            await _unitOfWork.Accounts.UpdateAsync(
                account with
                {
                    AvailableBalance = availableBalance,
                    ReservedBalance = account.ReservedBalance + margin
                },
                cancellationToken);
            await _unitOfWork.AccountActivities.AddAsync(
                new AccountActivity(
                    Guid.NewGuid(),
                    userId,
                    account.Id,
                    account.AccountNumber,
                    account.Name,
                    "CfdOpen",
                    instrument.Symbol,
                    $"Otwarcie pozycji CFD {instrument.Symbol} ({direction})",
                    -margin,
                    account.Currency,
                    availableBalance,
                    "CfdTransaction",
                    transaction.Id,
                    now),
                cancellationToken);
            await _auditService.LogUserActionAsync(
                new UserAuditEvent(
                    userId,
                    "CfdPositionOpened",
                    AuditOutcome.Succeeded,
                    "CfdPosition",
                    position.Id,
                    Details: new
                    {
                        transactionId = transaction.Id,
                        instrument = instrument.Symbol,
                        direction,
                        quantity,
                        leverage
                    }),
                cancellationToken);
            await _unitOfWork.CommitAsync(cancellationToken);

            return Result<CfdPositionDto>.Success(MapToDto(position));
        }
        catch (DbUpdateConcurrencyException ex)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            _logger.LogWarning(ex, "Concurrent account update while opening CFD position for {AccountId}", accountId);
            return await FailAsync(userId, "CfdPositionOpenFailed", "ConcurrentUpdate", "Account changed during the operation. Please retry.", null, CancellationToken.None);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            await LogUserFailureAsync(userId, "CfdPositionOpenFailed", "OPERATION_CANCELLED", null, CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            _logger.LogError(ex, "Failed to open CFD position for account {AccountId}", accountId);
            return await FailAsync(userId, "CfdPositionOpenFailed", "TransactionError", "The CFD position could not be opened.", null, CancellationToken.None);
        }
    }

    public async Task<Result<CfdPositionDto>> ClosePositionAsync(
        Guid userId,
        Guid accountId,
        Guid positionId,
        decimal requestedPrice,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty || accountId == Guid.Empty || positionId == Guid.Empty)
            return await FailAsync(userId, "CfdPositionCloseFailed", "InvalidIdentity", "A valid user, account, and position are required.", positionId, cancellationToken);
        if (requestedPrice <= 0)
            return await FailAsync(userId, "CfdPositionCloseFailed", "InvalidPrice", "Requested price must be greater than zero.", positionId, cancellationToken);

        try
        {
            await _unitOfWork.BeginTransactionAsync(cancellationToken);
            var position = await _unitOfWork.CfdPositions.GetByIdAsync(positionId, cancellationToken);
            if (position is null || position.UserId != userId || position.AccountId != accountId)
                return await RollbackFailureAsync(userId, "CfdPositionCloseFailed", "PositionNotFound", "Open position was not found for this account.", positionId, cancellationToken);
            if (position.Status != CfdPositionStatus.Open)
                return await RollbackFailureAsync(userId, "CfdPositionCloseFailed", "PositionNotOpen", "Position is already closed.", positionId, cancellationToken);

            if (!TryResolveMarketSymbol(position.Symbol, out var marketSymbol))
                return await RollbackFailureAsync(userId, "CfdPositionCloseFailed", "MarketDataUnavailable", "No market data feed is configured for this CFD instrument.", positionId, cancellationToken);

            var priceResult = await GetExecutionPriceAsync(marketSymbol, requestedPrice, cancellationToken);
            if (!priceResult.IsSuccess)
                return await RollbackFailureAsync(userId, "CfdPositionCloseFailed", priceResult.ErrorCode!, priceResult.ErrorMessage!, positionId, cancellationToken);

            var account = await _unitOfWork.Accounts.GetByIdAsync(accountId, cancellationToken);
            if (account is null || account.UserId != userId)
                return await RollbackFailureAsync(userId, "CfdPositionCloseFailed", "AccountNotFound", "Account was not found for this user.", positionId, cancellationToken);

            var exchangeRate = await GetConversionRateAsync(position.QuoteCurrency, account.Currency, cancellationToken);
            if (!exchangeRate.IsSuccess)
                return await RollbackFailureAsync(userId, "CfdPositionCloseFailed", exchangeRate.ErrorCode!, exchangeRate.ErrorMessage!, positionId, cancellationToken);

            var signedPriceChange = position.Direction == CfdPositionDirection.Long
                ? priceResult.Data!.Price - position.EntryPrice
                : position.EntryPrice - priceResult.Data!.Price;
            var quotePnl = RoundFinancialValue(signedPriceChange * position.Quantity * position.ContractSize);
            var realizedPnl = decimal.Round(quotePnl * exchangeRate.Data, AccountCurrencyPrecision, MidpointRounding.AwayFromZero);

            // Zabezpieczenie symulacji: pozycja nie może spowodować ujemnego salda konta.
            realizedPnl = Math.Max(realizedPnl, -position.ReservedMargin);
            var availableBalance = account.AvailableBalance + position.ReservedMargin + realizedPnl;
            var reservedBalance = account.ReservedBalance - position.ReservedMargin;
            if (reservedBalance < 0)
                return await RollbackFailureAsync(userId, "CfdPositionCloseFailed", "MarginInvariantViolation", "Reserved account margin is inconsistent.", positionId, cancellationToken);

            var now = _timeProvider.GetUtcNow();
            var closedPosition = position with
            {
                Status = CfdPositionStatus.Closed,
                ReservedMargin = 0m,
                ClosedAtUtc = now,
                ClosePrice = priceResult.Data.Price,
                RealizedPnl = realizedPnl
            };

            await _unitOfWork.CfdPositions.UpdateAsync(closedPosition, cancellationToken);
            var transaction = CreateTransaction(
                position,
                CfdTransactionType.Close,
                priceResult.Data.Price,
                position.InitialMargin,
                realizedPnl,
                position.QuoteCurrency,
                account.Currency,
                exchangeRate.Data,
                now);
            await _unitOfWork.CfdTransactions.AddAsync(transaction, cancellationToken);
            var cashMovement = position.ReservedMargin + realizedPnl;
            await _unitOfWork.Accounts.UpdateAsync(
                account with
                {
                    AvailableBalance = availableBalance,
                    ReservedBalance = reservedBalance
                },
                cancellationToken);
            await _unitOfWork.AccountActivities.AddAsync(
                new AccountActivity(
                    Guid.NewGuid(),
                    userId,
                    account.Id,
                    account.AccountNumber,
                    account.Name,
                    "CfdClose",
                    position.Symbol,
                    $"Zamknięcie pozycji CFD {position.Symbol} ({position.Direction})",
                    cashMovement,
                    account.Currency,
                    availableBalance,
                    "CfdTransaction",
                    transaction.Id,
                    now),
                cancellationToken);
            await _auditService.LogUserActionAsync(
                new UserAuditEvent(
                    userId,
                    "CfdPositionClosed",
                    AuditOutcome.Succeeded,
                    "CfdPosition",
                    position.Id,
                    Details: new
                    {
                        transactionId = transaction.Id,
                        realizedPnl
                    }),
                cancellationToken);
            await _unitOfWork.CommitAsync(cancellationToken);

            return Result<CfdPositionDto>.Success(MapToDto(closedPosition));
        }
        catch (DbUpdateConcurrencyException ex)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            _logger.LogWarning(ex, "Concurrent account update while closing CFD position {PositionId}", positionId);
            return await FailAsync(userId, "CfdPositionCloseFailed", "ConcurrentUpdate", "Account or position changed during the operation. Please retry.", positionId, CancellationToken.None);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            await LogUserFailureAsync(userId, "CfdPositionCloseFailed", "OPERATION_CANCELLED", positionId, CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            _logger.LogError(ex, "Failed to close CFD position {PositionId}", positionId);
            return await FailAsync(userId, "CfdPositionCloseFailed", "TransactionError", "The CFD position could not be closed.", positionId, CancellationToken.None);
        }
    }

    private async Task<Result<MarketPriceSnapshot>> GetExecutionPriceAsync(
        string symbol,
        decimal requestedPrice,
        CancellationToken cancellationToken)
    {
        var snapshot = await _marketData.GetLatestPriceSnapshotAsync(symbol, cancellationToken);
        if (snapshot is null || snapshot.Price <= 0)
            return Result<MarketPriceSnapshot>.Failure("PriceUnavailable", "No valid market price is currently available.");

        var age = _timeProvider.GetUtcNow() - snapshot.ObservedAtUtc;
        if (age < TimeSpan.Zero || age > MaximumPriceAge)
            return Result<MarketPriceSnapshot>.Failure("PriceStale", "Market price is stale. Please retry when a fresh price is available.");

        var deviationPercent = Math.Abs(snapshot.Price - requestedPrice) / requestedPrice * 100m;
        if (deviationPercent > MaximumPriceDeviationPercent)
            return Result<MarketPriceSnapshot>.Failure("PriceTolerance", "Market price moved beyond the allowed execution tolerance.");

        return Result<MarketPriceSnapshot>.Success(snapshot);
    }

    private static bool TryResolveMarketSymbol(string instrumentSymbol, out string marketSymbol)
    {
        if (CfdMarketDataSourceMap.TryGetSource(instrumentSymbol, out var source) &&
            string.Equals(source.Provider, "binance", StringComparison.OrdinalIgnoreCase))
        {
            marketSymbol = source.MarketSymbol;
            return true;
        }

        marketSymbol = string.Empty;
        return false;
    }

    private async Task<Result<decimal>> GetConversionRateAsync(
        string quoteCurrency,
        string accountCurrency,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var rate = await _exchangeService.ConvertCurrencyAsync(quoteCurrency, accountCurrency, 1m);
            if (rate <= 0)
                return Result<decimal>.Failure("CurrencyRateUnavailable", "No valid conversion rate is available.");

            return Result<decimal>.Success(rate);
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning(ex, "Currency conversion unavailable from {QuoteCurrency} to {AccountCurrency}", quoteCurrency, accountCurrency);
            return Result<decimal>.Failure("CurrencyRateUnavailable", "A conversion rate for the account currency is unavailable.");
        }
    }

    private async Task<Result<CfdPositionDto>> RollbackFailureAsync(
        Guid userId,
        string action,
        string errorCode,
        string errorMessage,
        Guid? positionId,
        CancellationToken cancellationToken)
    {
        await _unitOfWork.RollbackAsync(cancellationToken);
        return await FailAsync(userId, action, errorCode, errorMessage, positionId, CancellationToken.None);
    }

    private async Task<Result<CfdPositionDto>> FailAsync(
        Guid userId,
        string action,
        string errorCode,
        string errorMessage,
        Guid? positionId,
        CancellationToken cancellationToken)
    {
        await LogUserFailureAsync(userId, action, errorCode.ToUpperInvariant(), positionId, cancellationToken);
        return Failure(errorCode, errorMessage);
    }

    private Task LogUserFailureAsync(
        Guid userId,
        string action,
        string errorCode,
        Guid? positionId,
        CancellationToken cancellationToken)
    {
        if (userId == Guid.Empty)
            return Task.CompletedTask;

        return _auditService.LogUserActionAsync(
            new UserAuditEvent(
                userId,
                action,
                AuditOutcome.Failed,
                "CfdPosition",
                positionId,
                ErrorCode: errorCode),
            cancellationToken);
    }

    private async Task RollbackAfterExceptionAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _unitOfWork.RollbackAsync(cancellationToken);
        }
        catch (Exception rollbackException)
        {
            _logger.LogError(rollbackException, "Failed to roll back CFD trading transaction");
        }
    }

    private static CfdTransaction CreateTransaction(
        CfdPosition position,
        CfdTransactionType type,
        decimal executionPrice,
        decimal marginAmount,
        decimal realizedPnl,
        string quoteCurrency,
        string accountCurrency,
        decimal conversionRate,
        DateTimeOffset createdAtUtc) =>
        new(
            Guid.NewGuid(),
            position.Id,
            position.UserId,
            position.AccountId,
            position.InstrumentId,
            position.Symbol,
            type,
            position.Direction,
            position.Quantity,
            executionPrice,
            position.Leverage,
            RoundFinancialValue(position.Quantity * position.ContractSize * executionPrice * conversionRate),
            marginAmount,
            realizedPnl,
            quoteCurrency,
            accountCurrency,
            conversionRate,
            createdAtUtc);

    private static decimal RoundFinancialValue(decimal value) =>
        decimal.Round(value, FinancialValuePrecision, MidpointRounding.AwayFromZero);

    private static CfdPositionDto MapToDto(CfdPosition position) =>
        new(
            position.Id,
            position.Symbol,
            position.Direction,
            position.Status.ToString(),
            position.Quantity,
            position.ContractSize,
            position.Leverage,
            position.EntryPrice,
            position.ClosePrice,
            position.NotionalValue,
            position.ReservedMargin,
            position.RealizedPnl,
            position.QuoteCurrency,
            position.AccountCurrency,
            position.OpenedAtUtc,
            position.ClosedAtUtc);

    private static CfdTransactionDto MapToTransactionDto(CfdTransaction transaction) =>
        new(
            transaction.Id,
            transaction.PositionId,
            transaction.Symbol,
            transaction.Type,
            transaction.Direction,
            transaction.Quantity,
            transaction.ExecutionPrice,
            transaction.Leverage,
            transaction.NotionalValue,
            transaction.MarginAmount,
            transaction.RealizedPnl,
            transaction.QuoteCurrency,
            transaction.Currency,
            transaction.CreatedAtUtc);

    private static Result<CfdPositionDto> Failure(string errorCode, string errorMessage) =>
        Result<CfdPositionDto>.Failure(errorCode, errorMessage);
}
