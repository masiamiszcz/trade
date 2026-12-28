using System.Text;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using TradingPlatform.Api.Middleware;
using TradingPlatform.Core.Models;
using TradingPlatform.Core.Validators;

namespace TradingPlatform.Tests;

public sealed class SecurityHardeningTests
{
    [Theory]
    [InlineData("Short1!")]
    [InlineData("LongPassword12")]
    public async Task RegistrationValidator_RejectsWeakPasswords(string password)
    {
        var validator = new RegisterRequestValidator();
        var request = new RegisterRequest(
            "valid_user",
            "user@example.com",
            "First",
            "Last",
            password);

        var result = await validator.ValidateAsync(request);

        Assert.Contains(result.Errors, error => error.PropertyName == nameof(RegisterRequest.Password));
    }

    [Fact]
    public async Task RegistrationValidator_AcceptsPasswordMeetingPolicy()
    {
        var validator = new RegisterRequestValidator();
        var request = new RegisterRequest(
            "valid_user",
            "user@example.com",
            "First",
            "Last",
            "LongEnough12!");

        var result = await validator.ValidateAsync(request);

        Assert.DoesNotContain(result.Errors, error => error.PropertyName == nameof(RegisterRequest.Password));
    }

    [Fact]
    public async Task ExceptionMiddleware_DoesNotExposeUnexpectedExceptionDetails()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();
        var middleware = new ExceptionHandlingMiddleware(
            _ => throw new Exception("database password leaked"),
            NullLogger<ExceptionHandlingMiddleware>.Instance);

        await middleware.InvokeAsync(context);

        context.Response.Body.Position = 0;
        var response = await new StreamReader(context.Response.Body, Encoding.UTF8).ReadToEndAsync();

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.Contains("An unexpected error occurred.", response);
        Assert.DoesNotContain("database password leaked", response);
    }
}
