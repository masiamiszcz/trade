using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.UnitOfWork;

namespace TradingPlatform.Data.Services
{
    public class PortfolioTransactionService : IPortfolioTransactionService
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IBinanceWebSocketService _priceService;
        private readonly IExchangeService _exchangeService;
        private readonly IAuditService _auditService;
        private readonly ILogger<PortfolioTransactionService> _logger;
        private readonly TimeProvider _timeProvider;
        private readonly decimal _priceTolerance;
        private readonly TimeSpan _maximumPriceAge;

        public PortfolioTransactionService(
            IUnitOfWork unitOfWork, 
            IBinanceWebSocketService priceService,
            IExchangeService exchangeService,
            IAuditService auditService,
            ILogger<PortfolioTransactionService> logger,
            IConfiguration configuration,
            TimeProvider timeProvider)
        {
            _unitOfWork = unitOfWork ?? throw new ArgumentNullException(nameof(unitOfWork));
            _priceService = priceService ?? throw new ArgumentNullException(nameof(priceService));
            _exchangeService = exchangeService ?? throw new ArgumentNullException(nameof(exchangeService));
            _auditService = auditService ?? throw new ArgumentNullException(nameof(auditService));
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

            ArgumentNullException.ThrowIfNull(configuration);
            var configuredTolerance = configuration["CryptoTrading:PriceTolerance"];
            if (!decimal.TryParse(configuredTolerance, NumberStyles.Number, CultureInfo.InvariantCulture, out var priceTolerance)
                || priceTolerance <= 0m
                || priceTolerance > 1m)
            {
                throw new InvalidOperationException(
                    "Configuration value 'CryptoTrading:PriceTolerance' must be a number greater than 0 and no greater than 1.");
            }

            _priceTolerance = priceTolerance;

            var configuredMaxPriceAge = configuration["CryptoTrading:MaxPriceAgeSeconds"];
            if (!int.TryParse(configuredMaxPriceAge, NumberStyles.None, CultureInfo.InvariantCulture, out var maxPriceAgeSeconds)
                || maxPriceAgeSeconds <= 0)
            {
                throw new InvalidOperationException(
                    "Configuration value 'CryptoTrading:MaxPriceAgeSeconds' must be a positive number of seconds.");
            }

            _maximumPriceAge = TimeSpan.FromSeconds(maxPriceAgeSeconds);
        }

        public async Task<Result<CryptoTransactionDto>> ExecuteBuyAsync(Guid accountId, string symbol, decimal quantity, decimal requestedPrice, decimal tolerancePercent, CancellationToken cancellationToken)
        {
            if (quantity <= 0)
            {
                await LogFailureForAccountAsync(accountId, "CryptoPurchaseFailed", "INVALID_QUANTITY", null, cancellationToken);
                return Result<CryptoTransactionDto>.Failure("InvalidQuantity", "Quantity must be greater than zero");
            }
            if (requestedPrice <= 0)
            {
                await LogFailureForAccountAsync(accountId, "CryptoPurchaseFailed", "INVALID_PRICE", null, cancellationToken);
                return Result<CryptoTransactionDto>.Failure("InvalidPrice", "Requested price must be greater than zero");
            }

            var priceResult = await GetFreshExecutionPriceAsync(symbol, cancellationToken);
            if (!priceResult.IsSuccess)
            {
                await LogFailureForAccountAsync(
                    accountId,
                    "CryptoPurchaseFailed",
                    priceResult.ErrorCode == "PriceStale" ? "PRICE_STALE" : "PRICE_UNAVAILABLE",
                    null,
                    cancellationToken);
                return Result<CryptoTransactionDto>.Failure(
                    priceResult.ErrorCode!,
                    priceResult.ErrorMessage!);
            }

            var executionPrice = priceResult.Data!.Price;
            if (!ValidatePriceTolerance(requestedPrice, executionPrice))
            {
                await LogFailureForAccountAsync(accountId, "CryptoPurchaseFailed", "PRICE_TOLERANCE", null, cancellationToken);
                return Result<CryptoTransactionDto>.Failure("PriceTolerance", FormattableString.Invariant($"Execution price differs by more than {_priceTolerance * 100m:0.####}%. Requested: {requestedPrice}, Current: {executionPrice}"));
            }

            return await ExecuteBuyAsyncImpl(accountId, symbol, quantity, requestedPrice, executionPrice, cancellationToken);
        }

        private async Task<Result<CryptoTransactionDto>> ExecuteBuyAsyncImpl(Guid accountId, string symbol, decimal quantity, decimal requestedPrice, decimal executionPrice, CancellationToken cancellationToken)
        {
            var txId = Guid.NewGuid();
            var totalValue = Math.Round(quantity * executionPrice, 8);

            try
            {
                await _unitOfWork.BeginTransactionAsync(cancellationToken);

                var account = await _unitOfWork.Accounts.GetByIdAsync(accountId, cancellationToken);
                
                if (account == null)
                {
                    _logger.LogError("❌ Account NOT FOUND for ID: {AccountId}", accountId);
                    await _unitOfWork.RollbackAsync(cancellationToken);
                    await LogFailureForAccountAsync(accountId, "CryptoPurchaseFailed", "ACCOUNT_NOT_FOUND", txId, CancellationToken.None);
                    return Result<CryptoTransactionDto>.Failure("AccountNotFound", "Account not found");
                }

                var instrument = await _unitOfWork.Instruments.GetBySymbolAsync(
                    symbol,
                    InstrumentType.Crypto,
                    cancellationToken);
                if (instrument == null)
                {
                    await _unitOfWork.RollbackAsync(cancellationToken);
                    await LogFailureForAccountAsync(account.UserId, "CryptoPurchaseFailed", "INSTRUMENT_NOT_FOUND", txId, CancellationToken.None);
                    return Result<CryptoTransactionDto>.Failure("InstrumentNotFound", $"Instrument '{symbol}' not found. Please contact admin to add this instrument.");
                }

                var amountInAccountCurrency = decimal.Round(
                    await _exchangeService.ConvertCurrencyAsync(instrument.QuoteCurrency, account.Currency, totalValue),
                    2,
                    MidpointRounding.AwayFromZero);
                if (account.AvailableBalance < amountInAccountCurrency)
                {
                    await _unitOfWork.RollbackAsync(cancellationToken);
                    await LogFailureForAccountAsync(account.UserId, "CryptoPurchaseFailed", "INSUFFICIENT_FUNDS", txId, CancellationToken.None);
                    return Result<CryptoTransactionDto>.Failure("InsufficientFunds", "Not enough available balance");
                }
                var instrumentId = instrument.Id;

                var completedTx = new Core.Interfaces.CryptoTransaction(
                    txId,
                    account.UserId,
                    accountId,
                    instrumentId,
                    symbol,
                    TransactionType.Buy.ToString(),
                    quantity,
                    requestedPrice,
                    executionPrice,
                    totalValue,
                    TransactionStatus.Completed.ToString(),
                    "USD",
                    DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow,
                    null
                );

                await _unitOfWork.CryptoTransactions.AddAsync(completedTx, cancellationToken);

                var updatedAccount = account with { AvailableBalance = account.AvailableBalance - amountInAccountCurrency };
                await _unitOfWork.Accounts.UpdateAsync(updatedAccount, cancellationToken);
                await _unitOfWork.AccountActivities.AddAsync(
                    new Core.Models.AccountActivity(
                        Guid.NewGuid(),
                        account.UserId,
                        account.Id,
                        account.AccountNumber,
                        account.Name,
                        "CryptoBuy",
                        symbol,
                        $"Kupno {symbol}",
                        -amountInAccountCurrency,
                        account.Currency,
                        updatedAccount.AvailableBalance,
                        "CryptoTransaction",
                        completedTx.Id,
                        completedTx.CreatedAt),
                    cancellationToken);

                var position = await _unitOfWork.Positions.GetByUserAndSymbolAsync(account.UserId, symbol, cancellationToken);
                if (position == null)
                {
                    var newPosition = new Core.Interfaces.Position(
                        Guid.NewGuid(),
                        account.UserId,
                        accountId,
                        instrumentId,
                        symbol,
                        quantity,
                        0m,
                        executionPrice,
                        DateTimeOffset.UtcNow,
                        DateTimeOffset.UtcNow
                    );

                    await _unitOfWork.Positions.AddAsync(newPosition, cancellationToken);
                }
                else
                {
                    var newQty = position.Quantity + quantity;
                    var avg = (position.AverageOpenPrice * position.Quantity + executionPrice * quantity) / newQty;
                    var updatedPosition = position with { Quantity = newQty, AverageOpenPrice = avg, LastUpdatedAt = DateTimeOffset.UtcNow };
                    await _unitOfWork.Positions.UpdateAsync(updatedPosition, cancellationToken);
                }

                await _auditService.LogUserActionAsync(
                    new Core.Models.UserAuditEvent(
                        account.UserId,
                        "CryptoPurchase",
                        AuditOutcome.Succeeded,
                        "CryptoTransaction",
                        completedTx.Id,
                        Details: new { symbol, quantity, transactionId = completedTx.Id }),
                    cancellationToken);
                await _unitOfWork.CommitAsync(cancellationToken);

                var dto = new CryptoTransactionDto(
                    completedTx.Id,
                    completedTx.Symbol,
                    completedTx.Type,
                    completedTx.Quantity,
                    completedTx.RequestedPrice,
                    completedTx.ExecutionPrice,
                    completedTx.TotalValue,
                    completedTx.Status,
                    completedTx.Currency,
                    completedTx.CreatedAt,
                    completedTx.CompletedAt,
                    completedTx.ErrorReason);

                return Result<CryptoTransactionDto>.Success(dto);
            }
            catch (Exception ex)
            {
                try { await _unitOfWork.RollbackAsync(cancellationToken); } catch { }
                await LogFailureForAccountAsync(accountId, "CryptoPurchaseFailed", "TRANSACTION_ERROR", txId, CancellationToken.None);
                return Result<CryptoTransactionDto>.Failure("TransactionError", ex.Message);
            }
        }

        public async Task<Result<CryptoTransactionDto>> ExecuteSellAsync(Guid accountId, string symbol, decimal quantity, decimal requestedPrice, decimal tolerancePercent, CancellationToken cancellationToken)
        {
            if (quantity <= 0)
            {
                await LogFailureForAccountAsync(accountId, "CryptoSaleFailed", "INVALID_QUANTITY", null, cancellationToken);
                return Result<CryptoTransactionDto>.Failure("InvalidQuantity", "Quantity must be greater than zero");
            }
            if (requestedPrice <= 0)
            {
                await LogFailureForAccountAsync(accountId, "CryptoSaleFailed", "INVALID_PRICE", null, cancellationToken);
                return Result<CryptoTransactionDto>.Failure("InvalidPrice", "Requested price must be greater than zero");
            }

            var priceResult = await GetFreshExecutionPriceAsync(symbol, cancellationToken);
            if (!priceResult.IsSuccess)
            {
                await LogFailureForAccountAsync(
                    accountId,
                    "CryptoSaleFailed",
                    priceResult.ErrorCode == "PriceStale" ? "PRICE_STALE" : "PRICE_UNAVAILABLE",
                    null,
                    cancellationToken);
                return Result<CryptoTransactionDto>.Failure(
                    priceResult.ErrorCode!,
                    priceResult.ErrorMessage!);
            }

            var executionPrice = priceResult.Data!.Price;
            if (!ValidatePriceTolerance(requestedPrice, executionPrice))
            {
                await LogFailureForAccountAsync(accountId, "CryptoSaleFailed", "PRICE_TOLERANCE", null, cancellationToken);
                return Result<CryptoTransactionDto>.Failure("PriceTolerance", FormattableString.Invariant($"Execution price differs by more than {_priceTolerance * 100m:0.####}%. Requested: {requestedPrice}, Current: {executionPrice}"));
            }

            return await ExecuteSellAsyncImpl(accountId, symbol, quantity, requestedPrice, executionPrice, cancellationToken);
        }

        private async Task<Result<CryptoTransactionDto>> ExecuteSellAsyncImpl(Guid accountId, string symbol, decimal quantity, decimal requestedPrice, decimal executionPrice, CancellationToken cancellationToken)
        {
            var txId = Guid.NewGuid();
            var totalValue = Math.Round(quantity * executionPrice, 8);

            try
            {
                await _unitOfWork.BeginTransactionAsync(cancellationToken);

                var account = await _unitOfWork.Accounts.GetByIdAsync(accountId, cancellationToken);
                
                if (account == null)
                {
                    _logger.LogError("❌ Account NOT FOUND for ID: {AccountId}", accountId);
                    await _unitOfWork.RollbackAsync(cancellationToken);
                    await LogFailureForAccountAsync(accountId, "CryptoSaleFailed", "ACCOUNT_NOT_FOUND", txId, CancellationToken.None);
                    return Result<CryptoTransactionDto>.Failure("AccountNotFound", "Account not found");
                }

                var position = await _unitOfWork.Positions.GetByUserAndSymbolAsync(account.UserId, symbol, cancellationToken);
                if (position == null || position.Quantity < quantity)
                {
                    await _unitOfWork.RollbackAsync(cancellationToken);
                    await LogFailureForAccountAsync(account.UserId, "CryptoSaleFailed", "INSUFFICIENT_POSITION", txId, CancellationToken.None);
                    return Result<CryptoTransactionDto>.Failure("InsufficientPosition", "Not enough quantity to sell");
                }

                var instrument = await _unitOfWork.Instruments.GetBySymbolAsync(
                    symbol,
                    InstrumentType.Crypto,
                    cancellationToken);
                if (instrument == null)
                {
                    await _unitOfWork.RollbackAsync(cancellationToken);
                    await LogFailureForAccountAsync(account.UserId, "CryptoSaleFailed", "INSTRUMENT_NOT_FOUND", txId, CancellationToken.None);
                    return Result<CryptoTransactionDto>.Failure("InstrumentNotFound", $"Instrument '{symbol}' not found. Please contact admin to add this instrument.");
                }

                var amountInAccountCurrency = decimal.Round(
                    await _exchangeService.ConvertCurrencyAsync(instrument.QuoteCurrency, account.Currency, totalValue),
                    2,
                    MidpointRounding.AwayFromZero);
                var instrumentId = instrument.Id;

                var completedTx = new Core.Interfaces.CryptoTransaction(
                    txId,
                    account.UserId,
                    accountId,
                    instrumentId,
                    symbol,
                    TransactionType.Sell.ToString(),
                    quantity,
                    requestedPrice,
                    executionPrice,
                    totalValue,
                    TransactionStatus.Completed.ToString(),
                    "USD",
                    DateTimeOffset.UtcNow,
                    DateTimeOffset.UtcNow,
                    null
                );

                await _unitOfWork.CryptoTransactions.AddAsync(completedTx, cancellationToken);

                var newQty = position.Quantity - quantity;
                if (newQty == 0)
                {
                    var zeroPos = position with { Quantity = 0m, ReservedQuantity = 0m, LastUpdatedAt = DateTimeOffset.UtcNow };
                    await _unitOfWork.Positions.UpdateAsync(zeroPos, cancellationToken);
                }
                else
                {
                    var updatedPosition = position with { Quantity = newQty, LastUpdatedAt = DateTimeOffset.UtcNow };
                    await _unitOfWork.Positions.UpdateAsync(updatedPosition, cancellationToken);
                }

                var updatedAccount = account with { AvailableBalance = account.AvailableBalance + amountInAccountCurrency };
                await _unitOfWork.Accounts.UpdateAsync(updatedAccount, cancellationToken);
                await _unitOfWork.AccountActivities.AddAsync(
                    new Core.Models.AccountActivity(
                        Guid.NewGuid(),
                        account.UserId,
                        account.Id,
                        account.AccountNumber,
                        account.Name,
                        "CryptoSell",
                        symbol,
                        $"Sprzedaż {symbol}",
                        amountInAccountCurrency,
                        account.Currency,
                        updatedAccount.AvailableBalance,
                        "CryptoTransaction",
                        completedTx.Id,
                        completedTx.CreatedAt),
                    cancellationToken);

                await _auditService.LogUserActionAsync(
                    new Core.Models.UserAuditEvent(
                        account.UserId,
                        "CryptoSale",
                        AuditOutcome.Succeeded,
                        "CryptoTransaction",
                        completedTx.Id,
                        Details: new { symbol, quantity, transactionId = completedTx.Id }),
                    cancellationToken);
                await _unitOfWork.CommitAsync(cancellationToken);

                var dto = new CryptoTransactionDto(
                    completedTx.Id,
                    completedTx.Symbol,
                    completedTx.Type,
                    completedTx.Quantity,
                    completedTx.RequestedPrice,
                    completedTx.ExecutionPrice,
                    completedTx.TotalValue,
                    completedTx.Status,
                    completedTx.Currency,
                    completedTx.CreatedAt,
                    completedTx.CompletedAt,
                    completedTx.ErrorReason);

                return Result<CryptoTransactionDto>.Success(dto);
            }
            catch (Exception ex)
            {
                try { await _unitOfWork.RollbackAsync(cancellationToken); } catch { }
                await LogFailureForAccountAsync(accountId, "CryptoSaleFailed", "TRANSACTION_ERROR", txId, CancellationToken.None);
                return Result<CryptoTransactionDto>.Failure("TransactionError", ex.Message);
            }
        }

        private async Task LogFailureForAccountAsync(
            Guid accountId,
            string action,
            string errorCode,
            Guid? transactionId,
            CancellationToken cancellationToken)
        {
            if (accountId == Guid.Empty)
                return;

            var account = await _unitOfWork.Accounts.GetByIdAsync(accountId, cancellationToken);
            if (account is null || account.UserId == Guid.Empty)
                return;

            await _auditService.LogUserActionAsync(
                new Core.Models.UserAuditEvent(
                    account.UserId,
                    action,
                    AuditOutcome.Failed,
                    "CryptoTransaction",
                    transactionId,
                    ErrorCode: errorCode),
                cancellationToken);
        }

        public async Task<Result<PortfolioSummaryDto>> GetPortfolioAsync(Guid userId, CancellationToken cancellationToken)
        {
            var positions = (await _unitOfWork.Positions.GetByUserIdAsync(userId, cancellationToken)).ToList();
            var items = new List<PortfolioPositionDto>();

            foreach (var p in positions)
            {
                var priceNullable = await _priceService.GetLatestPriceAsync(p.Symbol, cancellationToken);
                var currentPrice = priceNullable ?? p.AverageOpenPrice;
                var marketValue = currentPrice * p.Quantity;
                var pnl = (currentPrice - p.AverageOpenPrice) * p.Quantity;
                var pnlPercent = p.AverageOpenPrice == 0m ? 0m : (currentPrice - p.AverageOpenPrice) / p.AverageOpenPrice * 100m;

                items.Add(new PortfolioPositionDto(p.Symbol, p.Quantity, p.AverageOpenPrice, currentPrice, marketValue, pnl, pnlPercent));
            }

            var totalValue = items.Sum(i => i.TotalValue);
            var totalPnL = items.Sum(i => i.PnL);
            var costBasis = items.Sum(i => i.AverageOpenPrice * i.Quantity);
            var totalPnLPercent = costBasis == 0m ? 0m : totalPnL / costBasis * 100m;

            var summary = new PortfolioSummaryDto("USD", items, new PortfolioAggregateDto(totalValue, totalPnL, totalPnLPercent));

            return Result<PortfolioSummaryDto>.Success(summary);
        }

        public async Task<Result<PaginatedResult<CryptoTransactionDto>>> GetTransactionsAsync(Guid userId, int limit, int offset, string? type, string? status, CancellationToken cancellationToken)
        {
            var txs = (await _unitOfWork.CryptoTransactions.GetFilteredPageByUserAsync(
                userId, type, status, limit, offset, cancellationToken)).ToList();
            var total = await _unitOfWork.CryptoTransactions.GetCountFilteredByUserAsync(
                userId, type, status, cancellationToken);

            var items = txs.Select(t => new CryptoTransactionDto(
                t.Id,
                t.Symbol,
                t.Type,
                t.Quantity,
                t.RequestedPrice,
                t.ExecutionPrice,
                t.TotalValue,
                t.Status,
                t.Currency,
                t.CreatedAt,
                t.CompletedAt,
                t.ErrorReason)).ToList();

            var result = new PaginatedResult<CryptoTransactionDto>(items, total, limit, offset);
            return Result<PaginatedResult<CryptoTransactionDto>>.Success(result);
        }

        private bool ValidatePriceTolerance(decimal requestedPrice, decimal executionPrice)
        {
            var diff = Math.Abs(requestedPrice - executionPrice);
            var relDiff = executionPrice > 0 ? diff / executionPrice : diff;
            
            return relDiff <= _priceTolerance;
        }

        private async Task<Result<MarketPriceSnapshot>> GetFreshExecutionPriceAsync(
            string symbol,
            CancellationToken cancellationToken)
        {
            if (!_priceService.IsConnected)
            {
                return Result<MarketPriceSnapshot>.Failure(
                    "PriceUnavailable",
                    "Market data feed is disconnected.");
            }

            var snapshot = await _priceService.GetLatestPriceSnapshotAsync(symbol, cancellationToken);
            if (snapshot is null || snapshot.Price <= 0m)
            {
                return Result<MarketPriceSnapshot>.Failure(
                    "PriceUnavailable",
                    "No valid market price snapshot is available.");
            }

            var age = _timeProvider.GetUtcNow() - snapshot.ObservedAtUtc;
            if (age < TimeSpan.Zero || age > _maximumPriceAge)
            {
                return Result<MarketPriceSnapshot>.Failure(
                    "PriceStale",
                    "Market price is stale. Please retry when a fresh price is available.");
            }

            return Result<MarketPriceSnapshot>.Success(snapshot);
        }


    }
}
