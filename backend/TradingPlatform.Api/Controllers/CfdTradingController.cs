using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;

namespace TradingPlatform.Api.Controllers;

/// <summary>Authenticated CFD position and transaction endpoints.</summary>
[ApiController]
[Route("api/cfd/trading")]
[Authorize]
public sealed class CfdTradingController : ControllerBase
{
    private readonly ICfdTradingService _tradingService;
    private readonly IAccountService _accountService;

    public CfdTradingController(ICfdTradingService tradingService, IAccountService accountService)
    {
        _tradingService = tradingService;
        _accountService = accountService;
    }

    /// <summary>Returns validated trading parameters for a CFD instrument and the user's main account.</summary>
    [HttpGet("instruments/{symbol}/specification")]
    [ProducesResponseType(typeof(CfdTradingSpecificationDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CfdTradingSpecificationDto>> GetTradingSpecification(
        string symbol,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new ErrorResponseDto("InvalidUser", "User ID was not found in the token."));

        var account = await _accountService.GetMainAccountByUserIdAsync(userId, cancellationToken);
        if (account is null)
            return NotFound(new ErrorResponseDto("AccountNotFound", "Main account was not found."));

        var result = await _tradingService.GetTradingSpecificationAsync(
            userId, account.Id, symbol, cancellationToken);
        return result.IsSuccess
            ? Ok(result.Data)
            : MapError(result.ErrorCode!, result.ErrorMessage!);
    }

    /// <summary>Lists CFD positions for the authenticated user's main account.</summary>
    [HttpGet("positions")]
    [ProducesResponseType(typeof(IReadOnlyList<CfdPositionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<CfdPositionDto>>> GetPositions(
        [FromQuery] bool openOnly = true,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new ErrorResponseDto("InvalidUser", "User ID was not found in the token."));

        var account = await _accountService.GetMainAccountByUserIdAsync(userId, cancellationToken);
        if (account is null)
            return NotFound(new ErrorResponseDto("AccountNotFound", "Main account was not found."));

        var result = await _tradingService.GetPositionsAsync(userId, account.Id, openOnly, cancellationToken);
        return result.IsSuccess
            ? Ok(result.Data)
            : MapError(result.ErrorCode!, result.ErrorMessage!);
    }

    /// <summary>Returns a CFD position belonging to the authenticated user's main account.</summary>
    [HttpGet("positions/{positionId:guid}")]
    [ProducesResponseType(typeof(CfdPositionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CfdPositionDto>> GetPosition(
        Guid positionId,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new ErrorResponseDto("InvalidUser", "User ID was not found in the token."));

        var account = await _accountService.GetMainAccountByUserIdAsync(userId, cancellationToken);
        if (account is null)
            return NotFound(new ErrorResponseDto("AccountNotFound", "Main account was not found."));

        var result = await _tradingService.GetPositionAsync(userId, account.Id, positionId, cancellationToken);
        return result.IsSuccess
            ? Ok(result.Data)
            : MapError(result.ErrorCode!, result.ErrorMessage!);
    }

    /// <summary>Opens a CFD position using the authenticated user's main account.</summary>
    [HttpPost("positions")]
    [ProducesResponseType(typeof(CfdPositionDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CfdPositionDto>> OpenPosition(
        [FromBody] OpenCfdPositionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new ErrorResponseDto("InvalidUser", "User ID was not found in the token."));

        var account = await _accountService.GetMainAccountByUserIdAsync(userId, cancellationToken);
        if (account is null)
            return NotFound(new ErrorResponseDto("AccountNotFound", "Main account was not found."));

        var result = await _tradingService.OpenPositionAsync(
            userId,
            account.Id,
            request.Symbol.Trim().ToUpperInvariant(),
            request.Direction,
            request.Quantity,
            request.Leverage,
            request.RequestedPrice,
            cancellationToken);

        if (!result.IsSuccess)
            return MapError(result.ErrorCode!, result.ErrorMessage!);

        return CreatedAtAction(
            nameof(GetPosition),
            new { positionId = result.Data!.Id },
            result.Data);
    }

    /// <summary>Closes an open CFD position at the current market price.</summary>
    [HttpPost("positions/{positionId:guid}/close")]
    [ProducesResponseType(typeof(CfdPositionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<CfdPositionDto>> ClosePosition(
        Guid positionId,
        [FromBody] CloseCfdPositionRequestDto request,
        CancellationToken cancellationToken = default)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized(new ErrorResponseDto("InvalidUser", "User ID was not found in the token."));

        var account = await _accountService.GetMainAccountByUserIdAsync(userId, cancellationToken);
        if (account is null)
            return NotFound(new ErrorResponseDto("AccountNotFound", "Main account was not found."));

        var result = await _tradingService.ClosePositionAsync(
            userId, account.Id, positionId, request.RequestedPrice, cancellationToken);

        return result.IsSuccess
            ? Ok(result.Data)
            : MapError(result.ErrorCode!, result.ErrorMessage!);
    }

    /// <summary>Returns paginated CFD execution history for the main account.</summary>
    [HttpGet("transactions")]
    [ProducesResponseType(typeof(PaginatedResult<CfdTransactionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ErrorResponseDto), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PaginatedResult<CfdTransactionDto>>> GetTransactions(
        [FromQuery] int limit = 50,
        [FromQuery] int offset = 0,
        CancellationToken cancellationToken = default)
    {
        if (limit is < 1 or > 500 || offset < 0)
            return BadRequest(new ErrorResponseDto(
                "InvalidPagination", "Limit must be between 1 and 500 and offset must be non-negative."));
        if (!TryGetUserId(out var userId))
            return Unauthorized(new ErrorResponseDto("InvalidUser", "User ID was not found in the token."));

        var account = await _accountService.GetMainAccountByUserIdAsync(userId, cancellationToken);
        if (account is null)
            return NotFound(new ErrorResponseDto("AccountNotFound", "Main account was not found."));

        var result = await _tradingService.GetTransactionsAsync(
            userId, account.Id, limit, offset, cancellationToken);
        return result.IsSuccess
            ? Ok(result.Data)
            : MapError(result.ErrorCode!, result.ErrorMessage!);
    }

    private bool TryGetUserId(out Guid userId)
    {
        var claim = User.FindFirst("sub")?.Value
            ?? User.FindFirst(ClaimTypes.NameIdentifier)?.Value
            ?? User.FindFirst("oid")?.Value;
        return Guid.TryParse(claim, out userId);
    }

    private ActionResult MapError(string errorCode, string errorMessage)
    {
        var response = new ErrorResponseDto(errorCode, errorMessage);
        return errorCode switch
        {
            "InvalidIdentity" => Unauthorized(response),
            "AccountNotFound" or "InstrumentNotFound" or "PositionNotFound" => NotFound(response),
            "AccountInactive" or "InstrumentUnavailable" or "TradingNotConfigured" or
                "ConcurrentUpdate" or "PositionNotOpen" or "MarginInvariantViolation" => Conflict(response),
            "PriceUnavailable" or "PriceStale" or "MarketDataUnavailable" or "CurrencyRateUnavailable" =>
                StatusCode(StatusCodes.Status503ServiceUnavailable, response),
            "TransactionError" => StatusCode(StatusCodes.Status500InternalServerError, response),
            _ => BadRequest(response)
        };
    }
}

/// <summary>Consistent error payload returned by CFD trading endpoints.</summary>
public sealed record ErrorResponseDto(string ErrorCode, string ErrorMessage);
