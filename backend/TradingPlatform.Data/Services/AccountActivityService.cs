using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Data.UnitOfWork;

namespace TradingPlatform.Data.Services;

public sealed class AccountActivityService : IAccountActivityService
{
    private const int AccountCurrencyPrecision = 2;
    private const decimal MaximumAccountAmount = 9_999_999_999_999_999.99m;
    private static readonly TimeSpan QuoteLifetime = TimeSpan.FromMinutes(2);

    private readonly IUnitOfWork _unitOfWork;
    private readonly IExchangeService _exchangeService;
    private readonly IAuditService _auditService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AccountActivityService> _logger;

    public AccountActivityService(
        IUnitOfWork unitOfWork,
        IExchangeService exchangeService,
        IAuditService auditService,
        TimeProvider timeProvider,
        ILogger<AccountActivityService> logger)
    {
        _unitOfWork = unitOfWork;
        _exchangeService = exchangeService;
        _auditService = auditService;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<Result<PaginatedResult<AccountActivityDto>>> GetHistoryAsync(
        Guid userId,
        int limit,
        int offset,
        Guid? accountId,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
            return Result<PaginatedResult<AccountActivityDto>>.Failure("InvalidUser", "A valid user is required.");
        if (limit is < 1 or > 500 || offset < 0)
            return Result<PaginatedResult<AccountActivityDto>>.Failure(
                "InvalidPagination", "Limit must be between 1 and 500 and offset must be non-negative.");

        var activities = await _unitOfWork.AccountActivities.GetByUserIdAsync(
            userId, accountId, limit, offset, cancellationToken);
        var total = await _unitOfWork.AccountActivities.GetCountByUserIdAsync(
            userId, accountId, cancellationToken);

        return Result<PaginatedResult<AccountActivityDto>>.Success(
            new PaginatedResult<AccountActivityDto>(
                activities.Select(MapToDto).ToArray(),
                total,
                limit,
                offset));
    }

    public Task<Result<AccountActivityDto>> DepositAsync(
        Guid userId,
        Guid accountId,
        decimal amount,
        string? description,
        CancellationToken cancellationToken = default) =>
        ApplyCashOperationAsync(
            userId, accountId, amount, description, TransferType.Deposit, cancellationToken);

    public Task<Result<AccountActivityDto>> WithdrawAsync(
        Guid userId,
        Guid accountId,
        decimal amount,
        string? description,
        CancellationToken cancellationToken = default) =>
        ApplyCashOperationAsync(
            userId, accountId, amount, description, TransferType.Withdrawal, cancellationToken);

    public async Task<Result<AccountTransferQuoteDto>> GetTransferQuoteAsync(
        Guid userId,
        Guid fromAccountId,
        Guid toAccountId,
        decimal amount,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
            return Result<AccountTransferQuoteDto>.Failure("InvalidUser", "A valid user is required.");
        var validation = ValidateAmount(amount);
        if (validation is not null)
            return Result<AccountTransferQuoteDto>.Failure("InvalidAmount", validation);
        if (fromAccountId == toAccountId)
            return Result<AccountTransferQuoteDto>.Failure(
                "SameAccountTransfer", "Source and destination accounts must be different.");

        var fromAccount = await GetOwnedActiveAccountAsync(userId, fromAccountId, cancellationToken);
        var toAccount = await GetOwnedActiveAccountAsync(userId, toAccountId, cancellationToken);
        if (fromAccount is null || toAccount is null)
            return Result<AccountTransferQuoteDto>.Failure(
                "AccountNotFound", "Both accounts must belong to the authenticated user and be active.");
        if (fromAccount.AvailableBalance < amount)
            return Result<AccountTransferQuoteDto>.Failure(
                "InsufficientFunds", "The source account does not have enough available funds.");

        try
        {
            var conversion = await _exchangeService.GetQuoteAsync(
                fromAccount.Currency, toAccount.Currency, amount, cancellationToken);
            var destinationAmount = RoundAmount(conversion.ConvertedAmount);
            if (destinationAmount <= 0m)
                return Result<AccountTransferQuoteDto>.Failure(
                    "InvalidConvertedAmount", "The converted transfer amount must be greater than zero.");
            if (toAccount.AvailableBalance + destinationAmount > MaximumAccountAmount)
                return Result<AccountTransferQuoteDto>.Failure(
                    "BalanceLimitExceeded", "The destination account would exceed the supported balance limit.");

            var now = _timeProvider.GetUtcNow();
            return Result<AccountTransferQuoteDto>.Success(new AccountTransferQuoteDto(
                fromAccount.Id,
                fromAccount.AccountNumber,
                fromAccount.Currency,
                toAccount.Id,
                toAccount.AccountNumber,
                toAccount.Currency,
                amount,
                destinationAmount,
                conversion.Rate,
                now.Add(QuoteLifetime)));
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning(ex, "No conversion rate for account transfer {FromCurrency}/{ToCurrency}",
                fromAccount.Currency, toAccount.Currency);
            return Result<AccountTransferQuoteDto>.Failure("ExchangeRateUnavailable", ex.Message);
        }
    }

    public async Task<Result<AccountTransferResultDto>> TransferAsync(
        Guid userId,
        AccountTransferRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
            return Result<AccountTransferResultDto>.Failure("InvalidUser", "A valid user is required.");
        var validation = ValidateAmount(request.Amount);
        if (validation is not null)
            return await FailTransferAsync(userId, "InvalidAmount", validation, cancellationToken);
        if (request.FromAccountId == request.ToAccountId)
            return await FailTransferAsync(userId, "SameAccountTransfer",
                "Source and destination accounts must be different.", cancellationToken);
        var nowUtc = _timeProvider.GetUtcNow();
        if (request.QuoteExpiresAtUtc <= nowUtc)
            return await FailTransferAsync(userId, "QuoteExpired",
                "The transfer quote expired. Request a new quote before confirming.", cancellationToken);
        if (request.QuoteExpiresAtUtc > nowUtc.Add(QuoteLifetime))
            return await FailTransferAsync(userId, "InvalidQuote",
                "The transfer quote expiry is invalid. Request a new quote before confirming.", cancellationToken);

        try
        {
            await _unitOfWork.BeginTransactionAsync(cancellationToken);
            var fromAccount = await GetOwnedActiveAccountAsync(
                userId, request.FromAccountId, cancellationToken);
            var toAccount = await GetOwnedActiveAccountAsync(
                userId, request.ToAccountId, cancellationToken);
            if (fromAccount is null || toAccount is null)
                return await RollbackFailureAsync(
                    userId,
                    "AccountNotFound", "Both accounts must belong to the authenticated user and be active.",
                    cancellationToken);
            if (fromAccount.AvailableBalance < request.Amount)
                return await RollbackFailureAsync(
                    userId,
                    "InsufficientFunds", "The source account does not have enough available funds.",
                    cancellationToken);

            var conversion = await _exchangeService.GetQuoteAsync(
                fromAccount.Currency, toAccount.Currency, request.Amount, cancellationToken);
            var destinationAmount = RoundAmount(conversion.ConvertedAmount);
            if (conversion.Rate != request.QuotedExchangeRate ||
                destinationAmount != request.QuotedDestinationAmount)
            {
                return await RollbackFailureAsync(
                    userId,
                    "QuoteChanged", "The exchange rate changed. Review a new quote before confirming.",
                    cancellationToken);
            }

            var now = _timeProvider.GetUtcNow();
            var sourceBalance = RoundAmount(fromAccount.AvailableBalance - request.Amount);
            var destinationBalance = RoundAmount(toAccount.AvailableBalance + destinationAmount);
            if (destinationBalance > MaximumAccountAmount)
                return await RollbackFailureAsync(
                    userId,
                    "BalanceLimitExceeded", "The destination account would exceed the supported balance limit.",
                    cancellationToken);
            var transferId = Guid.NewGuid();
            var description = NormalizeDescription(request.Description, "Przelew między własnymi kontami");

            await _unitOfWork.Accounts.UpdateAsync(
                fromAccount with { AvailableBalance = sourceBalance }, cancellationToken);
            await _unitOfWork.Accounts.UpdateAsync(
                toAccount with { AvailableBalance = destinationBalance }, cancellationToken);
            await _unitOfWork.AccountTransfers.AddAsync(new AccountTransfer(
                transferId,
                fromAccount.Id,
                toAccount.Id,
                request.Amount,
                fromAccount.Currency,
                destinationAmount,
                toAccount.Currency,
                conversion.Rate,
                TransferType.Internal,
                TransferStatus.Completed,
                description,
                now,
                now), cancellationToken);

            await AddActivityAsync(
                userId,
                fromAccount,
                "TransferOut",
                $"{description} — do {toAccount.AccountNumber}",
                -request.Amount,
                sourceBalance,
                transferId,
                now,
                cancellationToken);
            await AddActivityAsync(
                userId,
                toAccount,
                "TransferIn",
                $"{description} — z {fromAccount.AccountNumber}",
                destinationAmount,
                destinationBalance,
                transferId,
                now,
                cancellationToken);
            await _auditService.LogUserActionAsync(
                new UserAuditEvent(
                    userId,
                    "AccountTransferCompleted",
                    AuditOutcome.Succeeded,
                    "AccountTransfer",
                    transferId,
                    Details: new
                    {
                        sourceAccountId = fromAccount.Id,
                        destinationAccountId = toAccount.Id,
                        sourceAmount = request.Amount,
                        destinationAmount,
                        sourceCurrency = fromAccount.Currency,
                        destinationCurrency = toAccount.Currency
                    }),
                cancellationToken);
            await _unitOfWork.CommitAsync(cancellationToken);

            return Result<AccountTransferResultDto>.Success(new AccountTransferResultDto(
                transferId,
                fromAccount.Id,
                toAccount.Id,
                request.Amount,
                fromAccount.Currency,
                destinationAmount,
                toAccount.Currency,
                conversion.Rate,
                now));
        }
        catch (DbUpdateConcurrencyException ex)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            _logger.LogWarning(ex, "Concurrent account update during transfer for user {UserId}", userId);
            await LogUserFailureAsync(userId, "AccountTransferFailed", "CONCURRENT_UPDATE",
                "AccountTransfer", null, CancellationToken.None);
            return Result<AccountTransferResultDto>.Failure(
                "ConcurrentUpdate", "An account changed during the operation. Please request a new quote.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            await LogUserFailureAsync(userId, "AccountTransferFailed", "OPERATION_CANCELLED",
                "AccountTransfer", null, CancellationToken.None);
            throw;
        }
        catch (InvalidOperationException ex)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            _logger.LogWarning(ex, "No conversion rate for account transfer for user {UserId}", userId);
            await LogUserFailureAsync(userId, "AccountTransferFailed", "EXCHANGE_RATE_UNAVAILABLE",
                "AccountTransfer", null, CancellationToken.None);
            return Result<AccountTransferResultDto>.Failure(
                "ExchangeRateUnavailable", "The exchange rate is currently unavailable. Please try again.");
        }
        catch (Exception ex)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            _logger.LogError(ex, "Failed to transfer funds for user {UserId}", userId);
            await LogUserFailureAsync(userId, "AccountTransferFailed", "TRANSFER_ERROR",
                "AccountTransfer", null, CancellationToken.None);
            return Result<AccountTransferResultDto>.Failure(
                "TransactionError", "The transfer could not be completed.");
        }
    }

    private async Task<Result<AccountActivityDto>> ApplyCashOperationAsync(
        Guid userId,
        Guid accountId,
        decimal amount,
        string? description,
        TransferType transferType,
        CancellationToken cancellationToken)
    {
        var validation = ValidateAmount(amount);
        if (validation is not null)
            return userId == Guid.Empty
                ? Result<AccountActivityDto>.Failure("InvalidAmount", validation)
                : await FailCashOperationAsync(userId, transferType, "InvalidAmount", validation, cancellationToken);
        if (userId == Guid.Empty || accountId == Guid.Empty)
            return userId == Guid.Empty
                ? Result<AccountActivityDto>.Failure("InvalidIdentity", "A valid user and account are required.")
                : await FailCashOperationAsync(userId, transferType, "InvalidIdentity",
                    "A valid user and account are required.", cancellationToken);

        try
        {
            await _unitOfWork.BeginTransactionAsync(cancellationToken);
            var account = await GetOwnedActiveAccountAsync(userId, accountId, cancellationToken);
            if (account is null)
                return await RollbackActivityFailureAsync(
                    userId,
                    transferType,
                    "AccountNotFound", "Account was not found for this user.", cancellationToken);

            var isDeposit = transferType == TransferType.Deposit;
            if (!isDeposit && account.AvailableBalance < amount)
                return await RollbackActivityFailureAsync(
                    userId,
                    transferType,
                    "InsufficientFunds", "The account does not have enough available funds.", cancellationToken);

            var balanceAfter = RoundAmount(
                isDeposit ? account.AvailableBalance + amount : account.AvailableBalance - amount);
            if (balanceAfter > MaximumAccountAmount)
                return await RollbackActivityFailureAsync(
                    userId,
                    transferType,
                    "BalanceLimitExceeded", "The account would exceed the supported balance limit.",
                    cancellationToken);
            var now = _timeProvider.GetUtcNow();
            var transferId = Guid.NewGuid();
            var normalizedDescription = NormalizeDescription(
                description,
                isDeposit ? "Symulowana wpłata środków" : "Symulowana wypłata środków");

            await _unitOfWork.Accounts.UpdateAsync(
                account with { AvailableBalance = balanceAfter }, cancellationToken);
            await _unitOfWork.AccountTransfers.AddAsync(new AccountTransfer(
                transferId,
                isDeposit ? null : account.Id,
                isDeposit ? account.Id : null,
                amount,
                account.Currency,
                amount,
                account.Currency,
                1m,
                transferType,
                TransferStatus.Completed,
                normalizedDescription,
                now,
                now), cancellationToken);

            var activity = await AddActivityAsync(
                userId,
                account,
                isDeposit ? "Deposit" : "Withdrawal",
                normalizedDescription,
                isDeposit ? amount : -amount,
                balanceAfter,
                transferId,
                now,
                cancellationToken);
            await _auditService.LogUserActionAsync(
                new UserAuditEvent(
                    userId,
                    isDeposit ? "AccountDepositCompleted" : "AccountWithdrawalCompleted",
                    AuditOutcome.Succeeded,
                    "AccountTransfer",
                    transferId,
                    Details: new
                    {
                        accountId = account.Id,
                        amount,
                        currency = account.Currency
                    }),
                cancellationToken);
            await _unitOfWork.CommitAsync(cancellationToken);

            return Result<AccountActivityDto>.Success(MapToDto(activity));
        }
        catch (DbUpdateConcurrencyException ex)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            _logger.LogWarning(ex, "Concurrent account update during {TransferType} for {AccountId}",
                transferType, accountId);
            await LogUserFailureAsync(userId, GetCashAction(transferType), "CONCURRENT_UPDATE",
                "AccountTransfer", null, CancellationToken.None);
            return Result<AccountActivityDto>.Failure(
                "ConcurrentUpdate", "The account changed during the operation. Please retry.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            await LogUserFailureAsync(userId, GetCashAction(transferType), "OPERATION_CANCELLED",
                "AccountTransfer", null, CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            await RollbackAfterExceptionAsync(CancellationToken.None);
            _logger.LogError(ex, "Failed to apply {TransferType} for account {AccountId}", transferType, accountId);
            await LogUserFailureAsync(userId, GetCashAction(transferType), "CASH_OPERATION_ERROR",
                "AccountTransfer", null, CancellationToken.None);
            return Result<AccountActivityDto>.Failure("TransactionError", "The operation could not be completed.");
        }
    }

    private async Task<Account?> GetOwnedActiveAccountAsync(
        Guid userId,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        var account = await _unitOfWork.Accounts.GetByIdAsync(accountId, cancellationToken);
        return account?.UserId == userId && account.Status == AccountStatus.Active
            ? account
            : null;
    }

    private async Task<AccountActivity> AddActivityAsync(
        Guid userId,
        Account account,
        string activityType,
        string description,
        decimal amount,
        decimal balanceAfter,
        Guid referenceId,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        var activity = new AccountActivity(
            Guid.NewGuid(),
            userId,
            account.Id,
            account.AccountNumber,
            account.Name,
            activityType,
            null,
            description,
            amount,
            account.Currency,
            balanceAfter,
            "AccountTransfer",
            referenceId,
            createdAtUtc);
        await _unitOfWork.AccountActivities.AddAsync(activity, cancellationToken);
        return activity;
    }

    private async Task<Result<AccountActivityDto>> RollbackActivityFailureAsync(
        Guid userId,
        TransferType transferType,
        string errorCode,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        await _unitOfWork.RollbackAsync(cancellationToken);
        await LogUserFailureAsync(userId, GetCashAction(transferType), errorCode.ToUpperInvariant(),
            "AccountTransfer", null, CancellationToken.None);
        return Result<AccountActivityDto>.Failure(errorCode, errorMessage);
    }

    private async Task<Result<AccountTransferResultDto>> RollbackFailureAsync(
        Guid userId,
        string errorCode,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        await _unitOfWork.RollbackAsync(cancellationToken);
        await LogUserFailureAsync(userId, "AccountTransferFailed", errorCode.ToUpperInvariant(),
            "AccountTransfer", null, CancellationToken.None);
        return Result<AccountTransferResultDto>.Failure(errorCode, errorMessage);
    }

    private async Task<Result<AccountTransferResultDto>> FailTransferAsync(
        Guid userId,
        string errorCode,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        await LogUserFailureAsync(userId, "AccountTransferFailed", errorCode.ToUpperInvariant(),
            "AccountTransfer", null, cancellationToken);
        return Result<AccountTransferResultDto>.Failure(errorCode, errorMessage);
    }

    private async Task<Result<AccountActivityDto>> FailCashOperationAsync(
        Guid userId,
        TransferType transferType,
        string errorCode,
        string errorMessage,
        CancellationToken cancellationToken)
    {
        await LogUserFailureAsync(userId, GetCashAction(transferType), errorCode.ToUpperInvariant(),
            "AccountTransfer", null, cancellationToken);
        return Result<AccountActivityDto>.Failure(errorCode, errorMessage);
    }

    private Task LogUserFailureAsync(
        Guid userId,
        string action,
        string errorCode,
        string entityType,
        Guid? entityId,
        CancellationToken cancellationToken)
        => _auditService.LogUserActionAsync(
            new UserAuditEvent(
                userId,
                action,
                AuditOutcome.Failed,
                entityType,
                entityId,
                ErrorCode: errorCode),
            cancellationToken);

    private static string GetCashAction(TransferType transferType)
        => transferType == TransferType.Deposit ? "AccountDepositFailed" : "AccountWithdrawalFailed";

    private async Task RollbackAfterExceptionAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _unitOfWork.RollbackAsync(cancellationToken);
        }
        catch (Exception rollbackException)
        {
            _logger.LogError(rollbackException, "Failed to roll back an account operation.");
        }
    }

    private static AccountActivityDto MapToDto(AccountActivity activity) =>
        new(
            activity.Id,
            activity.AccountId,
            activity.AccountNumber,
            activity.AccountName,
            activity.ActivityType,
            activity.InstrumentSymbol,
            activity.Description,
            activity.Amount,
            activity.Currency,
            activity.BalanceAfter,
            activity.CreatedAtUtc,
            "Completed");

    private static decimal RoundAmount(decimal amount) =>
        decimal.Round(amount, AccountCurrencyPrecision, MidpointRounding.AwayFromZero);

    private static string? ValidateAmount(decimal amount)
    {
        if (amount <= 0m || amount > MaximumAccountAmount)
            return "Amount must be greater than zero and within the supported balance range.";
        if (amount != RoundAmount(amount))
            return "Amount must not have more than two decimal places.";
        return null;
    }

    private static string NormalizeDescription(string? description, string fallback)
    {
        var normalized = description?.Trim();
        return string.IsNullOrEmpty(normalized)
            ? fallback
            : normalized.Length <= 200 ? normalized : normalized[..200];
    }
}
