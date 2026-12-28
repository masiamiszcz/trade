using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace TradingPlatform.IntegrationTests;

internal sealed class IntegrationApiFactory(
    string sqlConnectionString,
    string redisConnectionString,
    string jwtSigningKey) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = sqlConnectionString,
                ["ConnectionStrings:Redis"] = redisConnectionString,
                ["ConnectionStrings:TokenRevocationRedis"] = redisConnectionString,
                ["Jwt:Issuer"] = "TradingPlatform.IntegrationTests",
                ["Jwt:Audience"] = "TradingPlatform.IntegrationTests",
                ["Jwt:Key"] = jwtSigningKey,
                ["Cors:AllowedOrigins:0"] = "https://localhost",
                ["BinanceCsv:Enabled"] = "false",
            });
        });

        builder.ConfigureTestServices(services => services.RemoveAll<IHostedService>());
    }
}
