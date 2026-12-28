using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TradingPlatform.Core.Dtos;
using TradingPlatform.Data.Context;

namespace TradingPlatform.IntegrationTests;

public sealed class AccountApiIntegrationTests(IntegrationTestFixture fixture)
    : IClassFixture<IntegrationTestFixture>
{
    [Fact]
    public async Task GetMainAccount_WithoutToken_ReturnsUnauthorized()
    {
        var response = await fixture.Client.GetAsync("/api/account/main");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetMainAccount_WithValidToken_ReturnsAccountFromSqlServer()
    {
        var userId = Guid.NewGuid();
        var mainAccountId = Guid.NewGuid();
        await fixture.SeedAccountsAsync(userId, mainAccountId, Guid.NewGuid());
        using var request = AuthenticatedRequest(HttpMethod.Get, "/api/account/main", userId);

        var response = await fixture.Client.SendAsync(request);
        var account = await response.Content.ReadFromJsonAsync<AccountDto>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(account);
        Assert.Equal(mainAccountId, account.Id);
        Assert.Equal(1_000m, account.AvailableBalance);
    }

    [Fact]
    public async Task Transfer_WithValidQuote_UpdatesBalancesAndWritesTransferLedger()
    {
        var userId = Guid.NewGuid();
        var mainAccountId = Guid.NewGuid();
        var subaccountId = Guid.NewGuid();
        await fixture.SeedAccountsAsync(userId, mainAccountId, subaccountId);

        var quoteRequest = new AccountTransferQuoteRequestDto(mainAccountId, subaccountId, 100m);
        using var quoteHttpRequest = AuthenticatedJsonRequest(
            HttpMethod.Post, "/api/account/transfers/quote", userId, quoteRequest);
        var quoteResponse = await fixture.Client.SendAsync(quoteHttpRequest);
        var quote = await quoteResponse.Content.ReadFromJsonAsync<AccountTransferQuoteDto>();

        Assert.Equal(HttpStatusCode.OK, quoteResponse.StatusCode);
        Assert.NotNull(quote);

        var transferRequest = new AccountTransferRequestDto(
            mainAccountId,
            subaccountId,
            quote.SourceAmount,
            quote.DestinationAmount,
            quote.ExchangeRate,
            quote.ExpiresAtUtc,
            "Integration test transfer");
        using var transferHttpRequest = AuthenticatedJsonRequest(
            HttpMethod.Post, "/api/account/transfers", userId, transferRequest);
        var transferResponse = await fixture.Client.SendAsync(transferHttpRequest);

        Assert.Equal(HttpStatusCode.OK, transferResponse.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TradingPlatformDbContext>();
        var accounts = await dbContext.Accounts
            .AsNoTracking()
            .Where(account => account.Id == mainAccountId || account.Id == subaccountId)
            .ToDictionaryAsync(account => account.Id);
        var transfer = await dbContext.AccountTransfers.AsNoTracking().SingleAsync();
        var activities = await dbContext.AccountActivities
            .AsNoTracking()
            .Where(activity => activity.ReferenceId == transfer.Id)
            .OrderBy(activity => activity.ActivityType)
            .ToListAsync();

        Assert.Equal(900m, accounts[mainAccountId].AvailableBalance);
        Assert.Equal(110m, accounts[subaccountId].AvailableBalance);
        Assert.Equal(100m, transfer.Amount);
        Assert.Equal(100m, transfer.DestinationAmount);
        Assert.Equal(new[] { "TransferIn", "TransferOut" }, activities.Select(activity => activity.ActivityType));
        Assert.Equal(new[] { 100m, -100m }, activities.Select(activity => activity.Amount));
    }

    [Fact]
    public async Task TransferQuote_WithInsufficientFunds_DoesNotChangeSqlState()
    {
        var userId = Guid.NewGuid();
        var mainAccountId = Guid.NewGuid();
        var subaccountId = Guid.NewGuid();
        await fixture.SeedAccountsAsync(userId, mainAccountId, subaccountId);

        var quoteRequest = new AccountTransferQuoteRequestDto(mainAccountId, subaccountId, 1_001m);
        using var request = AuthenticatedJsonRequest(
            HttpMethod.Post, "/api/account/transfers/quote", userId, quoteRequest);
        var response = await fixture.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        await using var scope = fixture.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TradingPlatformDbContext>();
        var accounts = await dbContext.Accounts
            .AsNoTracking()
            .Where(account => account.Id == mainAccountId || account.Id == subaccountId)
            .ToDictionaryAsync(account => account.Id);

        Assert.Equal(1_000m, accounts[mainAccountId].AvailableBalance);
        Assert.Equal(10m, accounts[subaccountId].AvailableBalance);
        Assert.Empty(await dbContext.AccountTransfers
            .AsNoTracking()
            .Where(transfer => transfer.FromAccountId == mainAccountId ||
                               transfer.ToAccountId == mainAccountId ||
                               transfer.FromAccountId == subaccountId ||
                               transfer.ToAccountId == subaccountId)
            .ToListAsync());
        Assert.Empty(await dbContext.AccountActivities
            .AsNoTracking()
            .Where(activity => activity.UserId == userId)
            .ToListAsync());
    }

    private HttpRequestMessage AuthenticatedRequest(HttpMethod method, string uri, Guid userId)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", fixture.CreateUserToken(userId));
        return request;
    }

    private HttpRequestMessage AuthenticatedJsonRequest<T>(
        HttpMethod method,
        string uri,
        Guid userId,
        T content)
    {
        var request = AuthenticatedRequest(method, uri, userId);
        request.Content = JsonContent.Create(content);
        return request;
    }
}
