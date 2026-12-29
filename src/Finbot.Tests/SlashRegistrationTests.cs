namespace Finbot.Tests;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Discord.Net.Rest;
using Discord.Rest;
using Finbot.Core;
using Finbot.Core.IEX;
using Finbot.Core.Portfolios;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

public sealed class SlashRegistrationTests
{
    [Theory]
    [InlineData(null, "applications/42/commands")]
    [InlineData(123UL, "applications/42/guilds/123/commands")]
    public async Task GatewayReadyRegistersEachCommandOnceInTheSelectedScope(ulong? guildId, string route)
    {
        var transport = Substitute.For<IRestClient>();
        transport.SendAsync(default, default, default(CancellationToken), false, default, default)
            .ReturnsForAnyArgs(call => Reply(call.ArgAt<string>(1) switch
            {
                var path when path.Contains("users/@me") => """{"id":"42","username":"Finbot","discriminator":"0001","bot":true}""",
                var path when path.Contains("applications/@me") => """{"id":"42","name":"Finbot","owner":{"id":"7","username":"Owner","discriminator":"0001"}}""",
                _ => "[]"
            }));
        transport.SendAsync(default, default, default(string), default, false, default, default)
            .ReturnsForAnyArgs(_ => Reply("[]"));

        using var client = new DiscordRestClient(new DiscordRestConfig { RestClientProvider = _ => transport });
        await client.LoginAsync(TokenType.Bot, "fake", validateToken: false);
        using var commands = SlashCommandHandler.CreateService(client);
        using var store = new TradingDatabase();
        await using var services = new ServiceCollection()
            .AddSingleton<IFinDataClient, SampleFinDataClient>()
            .AddSingleton<IPortfolioService>(store.Service())
            .BuildServiceProvider();
        var handler = new SlashCommandHandler(commands, services, NullLogger<SlashCommandHandler>.Instance);
        await handler.LoadAsync();

        await handler.RegisterAsync(guildId);
        await handler.RegisterAsync(guildId);

        var put = Assert.Single(transport.ReceivedCalls(), call =>
            call.GetMethodInfo().Name == "SendAsync" && call.GetArguments()[0] is "PUT");
        Assert.Equal(route, (string)put.GetArguments()[1]);
        using var payload = JsonDocument.Parse((string)put.GetArguments()[2]);
        var registered = payload.RootElement.EnumerateArray().ToDictionary(x => x.GetProperty("name").GetString());
        Assert.Equal(commands.SlashCommands.Select(c => c.Name).Order(), registered.Keys.Order());
        var options = registered["buy"].GetProperty("options");
        Assert.Equal("symbol", options[0].GetProperty("name").GetString());
        Assert.True(options[0].GetProperty("autocomplete").GetBoolean());
        Assert.Equal("quantity", options[1].GetProperty("name").GetString());
        Assert.Equal(1, options[1].GetProperty("min_value").GetDouble());
    }

    private static RestResponse Reply(string json) =>
        new(HttpStatusCode.OK, new(), new MemoryStream(Encoding.UTF8.GetBytes(json)));
}
