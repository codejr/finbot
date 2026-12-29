namespace Finbot.Tests;
using System;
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
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

public sealed class SlashRegistrationTests
{
    private const string OldCommands = """
        [{"id":"51","application_id":"42","version":"1","name":"retired","description":"Old command","type":1},
         {"id":"52","application_id":"42","version":"1","name":"buy","description":"Old buy","type":1}]
        """;
    private const string MixedCommands = """
        [{"id":"53","application_id":"42","version":"1","name":"retired","description":"Old command","type":1},
         {"id":"54","application_id":"42","version":"1","name":"buy","description":"","type":2},
         {"id":"55","application_id":"42","version":"1","name":"Save","description":"","type":3},
         {"id":"57","application_id":"42","version":"1","name":"buy","description":"Old buy","type":1}]
        """;

    [Theory]
    [InlineData(null, "applications/42/commands")]
    [InlineData(123UL, "applications/42/guilds/123/commands")]
    public async Task GatewayReadyReplacesOldCommandsOnceInTheSelectedScope(ulong? guildId, string route)
    {
        var transport = await RegisterTwiceAsync(guildId, OldCommands);
        var put = Assert.Single(transport.ReceivedCalls(), call =>
            call.GetMethodInfo().Name == "SendAsync" && call.GetArguments()[0] is "PUT");
        Assert.Equal(route, (string)put.GetArguments()[1]);
        using var payload = JsonDocument.Parse((string)put.GetArguments()[2]);
        var registered = payload.RootElement.EnumerateArray().ToDictionary(x => x.GetProperty("name").GetString());
        Assert.Equal(11, registered.Count);
        Assert.DoesNotContain("retired", registered.Keys);
        CheckBuyOptions(registered["buy"]);

        var deleted = transport.ReceivedCalls().Where(c => c.GetMethodInfo().Name == "SendAsync" &&
            c.GetArguments()[0] is "DELETE").Select(c => (string)c.GetArguments()[1]).ToArray();
        if (guildId.HasValue)
        {
            Assert.Empty(deleted);
            Assert.DoesNotContain(transport.ReceivedCalls(), c => c.GetMethodInfo().Name == "SendAsync" &&
                c.GetArguments()[1] is string path && (path.Contains("guilds/456") ||
                    path.StartsWith("applications/42/commands", StringComparison.Ordinal)));
        }
        else
        {
            Assert.Collection(deleted,
                path => Assert.Equal("applications/42/guilds/456/commands/53", path),
                path => Assert.Equal("applications/42/guilds/456/commands/57", path));
        }
    }

    [Theory]
    [InlineData(null, "applications/42/commands")]
    [InlineData(123UL, "applications/42/guilds/123/commands")]
    public async Task ExistingContextMenusSurviveSlashReplacement(ulong? guildId, string route)
    {
        var transport = await RegisterTwiceAsync(guildId, MixedCommands);
        var requests = transport.ReceivedCalls().Where(c => c.GetMethodInfo().Name == "SendAsync")
            .Select(c => c.GetArguments()).ToArray();
        Assert.DoesNotContain(requests, args => args[0] is "PUT");
        var registered = requests.Where(args => args[0] is "POST" && (string)args[1] == route)
            .Select(args => JsonSerializer.Deserialize<JsonElement>((string)args[2]))
            .ToDictionary(x => x.GetProperty("name").GetString());
        Assert.Equal(11, registered.Count);
        CheckBuyOptions(registered["buy"]);
        Assert.Contains(requests, args => args[0] is "DELETE" && (string)args[1] == route + "/53");
        Assert.DoesNotContain(requests, args => args[0] is "DELETE" &&
            (string)args[1] != route + "/53" && (string)args[1] != "applications/42/guilds/456/commands/53" &&
            (string)args[1] != "applications/42/guilds/456/commands/57");
    }

    private static void CheckBuyOptions(JsonElement buy)
    {
        var options = buy.GetProperty("options");
        Assert.Equal("symbol", options[0].GetProperty("name").GetString());
        Assert.True(options[0].GetProperty("autocomplete").GetBoolean());
        Assert.Equal("quantity", options[1].GetProperty("name").GetString());
        Assert.Equal(1, options[1].GetProperty("min_value").GetDouble());
    }

    private static async Task<IRestClient> RegisterTwiceAsync(ulong? guildId, string existing)
    {
        var transport = Substitute.For<IRestClient>();
        transport.SendAsync(default, default, default(CancellationToken), false, default, default)
            .ReturnsForAnyArgs(call => call.ArgAt<string>(0) == "DELETE"
                ? new RestResponse(HttpStatusCode.NoContent, new(), Stream.Null)
                : Reply(call.ArgAt<string>(1) switch
                {
                    var path when path.Contains("users/@me") => """{"id":"42","username":"Finbot","discriminator":"0001","bot":true}""",
                    var path when path.Contains("applications/@me") => """{"id":"42","name":"Finbot","owner":{"id":"7","username":"Owner","discriminator":"0001"}}""",
                    var path when path.Contains("guilds/456") => MixedCommands,
                    _ => existing
                }));
        var created = guildId.HasValue
            ? """{"id":"56","application_id":"42","guild_id":"123","version":"1","name":"buy","description":"New buy","type":1}"""
            : """{"id":"56","application_id":"42","version":"1","name":"buy","description":"New buy","type":1}""";
        transport.SendAsync(default, default, default(string), default, false, default, default)
            .ReturnsForAnyArgs(call => Reply(call.ArgAt<string>(0) == "POST" ? created : "[]"));

        using var client = new DiscordRestClient(new DiscordRestConfig { RestClientProvider = _ => transport });
        await client.LoginAsync(TokenType.Bot, "fake", validateToken: false);
        using var commands = SlashCommandHandler.CreateService(client);
        using var store = new TradingDatabase();
        await using var services = new ServiceCollection()
            .AddSingleton<IFinDataClient, SampleFinDataClient>()
            .AddSingleton<IPortfolioService>(store.Service())
            .BuildServiceProvider();
        var logger = Substitute.For<ILogger<SlashCommandHandler>>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        var handler = new SlashCommandHandler(commands, services, logger);
        await handler.LoadAsync();

        await handler.RegisterAsync(guildId, [456UL]);
        await handler.RegisterAsync(guildId, [456UL]);
        Assert.Empty(logger.ReceivedCalls().SelectMany(c => c.GetArguments()).OfType<Exception>());
        return transport;
    }

    private static RestResponse Reply(string json) =>
        new(HttpStatusCode.OK, new(), new MemoryStream(Encoding.UTF8.GetBytes(json)));
}
