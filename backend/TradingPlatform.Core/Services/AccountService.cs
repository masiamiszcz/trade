using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;
using TradingPlatform.Core.Dtos;

namespace TradingPlatform.Core.Services;

public sealed class AccountService : IAccountService
{
    public const int MaximumSubaccountsPerUser = 5;

    private static readonly HashSet<string> SupportedCurrencies =
        ["PLN", "EUR", "USD", "GBP"];

    private readonly IAccountRepository _accountRepository;

    public AccountService(IAccountRepository accountRepository)
    {
        _accountRepository = accountRepository;
    }

    public async Task<Account> CreateMainAccountAsync(Guid userId, string baseCurrency, decimal initialBalance = 10000, CancellationToken cancellationToken = default)
    {
        var accountNumber = GenerateAccountNumber();
        var account = new Account(
            Id: Guid.NewGuid(),
            UserId: userId,
            ParentAccountId: null,
            AccountNumber: accountNumber,
            Name: $"Main Account - {baseCurrency}",
            AccountType: AccountType.Main,
            Pillar: AccountPillar.General,
            Status: AccountStatus.Active,
            Currency: baseCurrency,
            AvailableBalance: initialBalance,
            ReservedBalance: 0,
            CreatedAtUtc: DateTimeOffset.UtcNow
        );

        await _accountRepository.AddAsync(account, cancellationToken);
        await _accountRepository.SaveChangesAsync(cancellationToken);

        return account;
    }

    public async Task<Result<AccountDto>> CreateSubaccountAsync(
        Guid userId,
        string name,
        AccountPillar pillar,
        string currency,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(currency))
            return Result<AccountDto>.Failure("InvalidAccountDetails", "Account name and currency are required.");

        var normalizedName = name.Trim();
        var normalizedCurrency = currency.Trim().ToUpperInvariant();
        if (userId == Guid.Empty)
            return Result<AccountDto>.Failure("InvalidUser", "A valid user is required.");
        if (normalizedName.Length is < 1 or > 100)
            return Result<AccountDto>.Failure("InvalidName", "Account name must contain between 1 and 100 characters.");
        if (pillar is not (AccountPillar.Stocks or AccountPillar.Crypto or AccountPillar.Cfd))
            return Result<AccountDto>.Failure("InvalidPillar", "Choose a supported subaccount category.");
        if (!SupportedCurrencies.Contains(normalizedCurrency))
            return Result<AccountDto>.Failure("UnsupportedCurrency", "Supported account currencies are PLN, EUR, USD, and GBP.");

        var mainAccount = await _accountRepository.GetMainAccountByUserIdAsync(userId, cancellationToken);
        if (mainAccount is null)
            return Result<AccountDto>.Failure("AccountNotFound", "Create a main account before adding a subaccount.");

        var now = DateTimeOffset.UtcNow;
        var account = new Account(
            Id: Guid.NewGuid(),
            UserId: userId,
            ParentAccountId: mainAccount.Id,
            AccountNumber: GenerateAccountNumber(),
            Name: normalizedName,
            AccountType: AccountType.Subaccount,
            Pillar: pillar,
            Status: AccountStatus.Active,
            Currency: normalizedCurrency,
            AvailableBalance: 0m,
            ReservedBalance: 0m,
            CreatedAtUtc: now);

        var added = await _accountRepository.TryAddSubaccountAsync(
            account, MaximumSubaccountsPerUser, cancellationToken);
        if (!added)
            return Result<AccountDto>.Failure(
                "SubaccountLimitReached",
                $"A user can have at most {MaximumSubaccountsPerUser} subaccounts.");

        return Result<AccountDto>.Success(MapToDto(account));
    }

    public async Task<Account?> GetMainAccountByUserIdAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _accountRepository.GetMainAccountByUserIdAsync(userId, cancellationToken);
    }

    public async Task<IEnumerable<Account>> GetUserAccountsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await _accountRepository.GetAccountsByUserIdAsync(userId, cancellationToken);
    }

    private static string GenerateAccountNumber()
    {
        // Format: ACC-YYYYMMDD-XXXXXXXX (random 8 chars)
        var timestamp = DateTime.UtcNow.ToString("yyyyMMdd");
        var randomPart = Guid.NewGuid().ToString("N")[..8].ToUpper();
        return $"ACC-{timestamp}-{randomPart}";
    }

    private static AccountDto MapToDto(Account account) =>
        new(
            account.Id,
            account.UserId,
            account.ParentAccountId,
            account.AccountNumber,
            account.Name,
            account.AccountType.ToString(),
            account.Pillar.ToString(),
            account.Status.ToString(),
            account.Currency,
            account.AvailableBalance,
            account.ReservedBalance,
            account.CreatedAtUtc);
}
