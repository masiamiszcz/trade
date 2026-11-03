using AutoMapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public sealed class AccountController : ControllerBase
{
    private readonly IAccountService _accountService;
    private readonly IAccountActivityService _activityService;
    private readonly IMapper _mapper;
    private readonly ILogger<AccountController> _logger;

    public AccountController(
        IAccountService accountService,
        IAccountActivityService activityService,
        IMapper mapper,
        ILogger<AccountController> logger)
    {
        _accountService = accountService;
        _activityService = activityService;
        _mapper = mapper;
        _logger = logger;
    }

    /// <summary>
    /// Get user's main account with balance
    /// </summary>
    [HttpGet("main")]
    public async Task<IActionResult> GetMainAccount(CancellationToken cancellationToken)
    {
        try
        {
            var userId = GetUserIdFromToken();
            if (userId == Guid.Empty)
            {
                return Unauthorized(new { message = "Invalid or missing user ID in token." });
            }

            var account = await _accountService.GetMainAccountByUserIdAsync(userId, cancellationToken);
            if (account is null)
            {
                return NotFound(new { message = "Main account not found." });
            }

            var accountDto = _mapper.Map<AccountDto>(account);
            return Ok(accountDto);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving main account");
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An error occurred while retrieving the account." });
        }
    }

    /// <summary>
    /// Get all user accounts
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetAllAccounts(CancellationToken cancellationToken)
    {
        try
        {
            var userId = GetUserIdFromToken();
            if (userId == Guid.Empty)
            {
                return Unauthorized(new { message = "Invalid or missing user ID in token." });
            }

            var accounts = await _accountService.GetUserAccountsAsync(userId, cancellationToken);
            var accountDtos = _mapper.Map<IEnumerable<AccountDto>>(accounts);
            return Ok(accountDtos);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error retrieving accounts");
            return StatusCode(StatusCodes.Status500InternalServerError, new { message = "An error occurred while retrieving accounts." });
        }
    }

    [HttpPost("subaccounts")]
    [ProducesResponseType(typeof(AccountDto), StatusCodes.Status201Created)]
    public async Task<IActionResult> CreateSubaccount(
        [FromBody] CreateSubaccountRequestDto request,
        CancellationToken cancellationToken)
    {
        var userId = GetUserIdFromToken();
        if (userId == Guid.Empty)
            return Unauthorized(new { message = "Invalid or missing user ID in token." });

        var result = await _accountService.CreateSubaccountAsync(
            userId, request.Name, request.Pillar, request.Currency, cancellationToken);
        if (!result.IsSuccess)
            return MapOperationError(result.ErrorCode!, result.ErrorMessage!);

        return CreatedAtAction(nameof(GetAllAccounts), null, result.Data);
    }

    [HttpGet("history")]
    [ProducesResponseType(typeof(PaginatedResult<AccountActivityDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetHistory(
        [FromQuery] int limit = 20,
        [FromQuery] int offset = 0,
        [FromQuery] Guid? accountId = null,
        CancellationToken cancellationToken = default)
    {
        var userId = GetUserIdFromToken();
        if (userId == Guid.Empty)
            return Unauthorized(new { message = "Invalid or missing user ID in token." });

        var result = await _activityService.GetHistoryAsync(
            userId, limit, offset, accountId, cancellationToken);
        if (!result.IsSuccess)
            return MapOperationError(result.ErrorCode!, result.ErrorMessage!);

        return Ok(result.Data);
    }

    [HttpPost("{accountId:guid}/deposit")]
    [ProducesResponseType(typeof(AccountActivityDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Deposit(
        Guid accountId,
        [FromBody] MoneyOperationRequestDto request,
        CancellationToken cancellationToken)
    {
        var userId = GetUserIdFromToken();
        if (userId == Guid.Empty)
            return Unauthorized(new { message = "Invalid or missing user ID in token." });

        var result = await _activityService.DepositAsync(
            userId, accountId, request.Amount, request.Description, cancellationToken);
        return result.IsSuccess
            ? Ok(result.Data)
            : MapOperationError(result.ErrorCode!, result.ErrorMessage!);
    }

    [HttpPost("{accountId:guid}/withdraw")]
    [ProducesResponseType(typeof(AccountActivityDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Withdraw(
        Guid accountId,
        [FromBody] MoneyOperationRequestDto request,
        CancellationToken cancellationToken)
    {
        var userId = GetUserIdFromToken();
        if (userId == Guid.Empty)
            return Unauthorized(new { message = "Invalid or missing user ID in token." });

        var result = await _activityService.WithdrawAsync(
            userId, accountId, request.Amount, request.Description, cancellationToken);
        return result.IsSuccess
            ? Ok(result.Data)
            : MapOperationError(result.ErrorCode!, result.ErrorMessage!);
    }

    [HttpPost("transfers/quote")]
    [ProducesResponseType(typeof(AccountTransferQuoteDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetTransferQuote(
        [FromBody] AccountTransferQuoteRequestDto request,
        CancellationToken cancellationToken)
    {
        var userId = GetUserIdFromToken();
        if (userId == Guid.Empty)
            return Unauthorized(new { message = "Invalid or missing user ID in token." });

        var result = await _activityService.GetTransferQuoteAsync(
            userId,
            request.FromAccountId,
            request.ToAccountId,
            request.Amount,
            cancellationToken);
        return result.IsSuccess
            ? Ok(result.Data)
            : MapOperationError(result.ErrorCode!, result.ErrorMessage!);
    }

    [HttpPost("transfers")]
    [ProducesResponseType(typeof(AccountTransferResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Transfer(
        [FromBody] AccountTransferRequestDto request,
        CancellationToken cancellationToken)
    {
        var userId = GetUserIdFromToken();
        if (userId == Guid.Empty)
            return Unauthorized(new { message = "Invalid or missing user ID in token." });

        var result = await _activityService.TransferAsync(userId, request, cancellationToken);
        return result.IsSuccess
            ? Ok(result.Data)
            : MapOperationError(result.ErrorCode!, result.ErrorMessage!);
    }

    private Guid GetUserIdFromToken()
    {
        var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("sub")?.Value
            ?? User.FindFirst("oid")?.Value;
        if (Guid.TryParse(userIdClaim, out var userId))
        {
            return userId;
        }
        return Guid.Empty;
    }

    private IActionResult MapOperationError(string errorCode, string errorMessage)
    {
        var response = new { errorCode, errorMessage };
        return errorCode switch
        {
            "AccountNotFound" => NotFound(response),
            "InsufficientFunds" or "SubaccountLimitReached" or "AccountInactive" or
                "ConcurrentUpdate" or "QuoteExpired" or "QuoteChanged" or
                    "SameAccountTransfer" or "BalanceLimitExceeded" => Conflict(response),
            "ExchangeRateUnavailable" => StatusCode(StatusCodes.Status503ServiceUnavailable, response),
            "TransactionError" => StatusCode(StatusCodes.Status500InternalServerError, response),
            _ => BadRequest(response)
        };
    }
}
