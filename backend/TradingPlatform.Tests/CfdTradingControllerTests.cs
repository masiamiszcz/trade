using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using TradingPlatform.Api.Controllers;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Core.Enums;
using TradingPlatform.Core.Interfaces;
using TradingPlatform.Core.Models;

namespace TradingPlatform.Tests;

public sealed class CfdTradingControllerTests
{
    private readonly Mock<ICfdTradingService> _tradingService = new();
    private readonly Mock<IAccountService> _accountService = new();
    private readonly CfdTradingController _controller;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _accountId = Guid.NewGuid();

    public CfdTradingControllerTests()
    {
        _controller = new CfdTradingController(_tradingService.Object, _accountService.Object);
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(
                    new ClaimsIdentity([new Claim("sub", _userId.ToString())], "test"))
            }
        };
        _accountService.Setup(x => x.GetMainAccountByUserIdAsync(_userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Account(
                _accountId,
                _userId,
                null,
                "ACC-TEST",
                "Main account",
                AccountType.Main,
                AccountPillar.General,
                AccountStatus.Active,
                "USD",
                1000m,
                0m,
                DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task OpenPosition_UsesAuthenticatedUsersMainAccountAndReturnsCreated()
    {
        var position = CreatePosition();
        _tradingService.Setup(x => x.OpenPositionAsync(
                _userId,
                _accountId,
                "BTCUSDT",
                CfdPositionDirection.Long,
                0.01m,
                2m,
                65000m,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<CfdPositionDto>.Success(position));

        var response = await _controller.OpenPosition(
            new OpenCfdPositionRequestDto
            {
                Symbol = "btcusdt",
                Direction = CfdPositionDirection.Long,
                Quantity = 0.01m,
                Leverage = 2m,
                RequestedPrice = 65000m
            });

        var created = Assert.IsType<CreatedAtActionResult>(response.Result);
        Assert.Equal(nameof(CfdTradingController.GetPosition), created.ActionName);
        Assert.Equal(position, created.Value);
    }

    [Fact]
    public async Task GetPosition_ReturnsNotFoundWhenServiceRejectsForeignPosition()
    {
        _tradingService.Setup(x => x.GetPositionAsync(
                _userId, _accountId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result<CfdPositionDto>.Failure("PositionNotFound", "Position not found."));

        var response = await _controller.GetPosition(Guid.NewGuid());

        Assert.IsType<NotFoundObjectResult>(response.Result);
    }

    [Fact]
    public async Task GetTransactions_RejectsInvalidPagination()
    {
        var response = await _controller.GetTransactions(limit: 0);

        Assert.IsType<BadRequestObjectResult>(response.Result);
        _tradingService.Verify(x => x.GetTransactionsAsync(
            It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<int>(), It.IsAny<int>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    private CfdPositionDto CreatePosition() =>
        new(
            Guid.NewGuid(),
            "BTCUSDT",
            CfdPositionDirection.Long,
            "Open",
            0.01m,
            1m,
            2m,
            65000m,
            null,
            650m,
            325m,
            null,
            "USDT",
            "USD",
            DateTimeOffset.UtcNow,
            null);
}
