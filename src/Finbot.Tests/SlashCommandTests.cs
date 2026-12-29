namespace Finbot.Tests;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Finbot.Core;
using Finbot.Core.IEX;
using Finbot.Core.IEX.Models;
using Finbot.Core.Portfolios;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

public sealed class SlashCommandTests : IAsyncLifetime, IAsyncDisposable
{
    private static readonly string[] CommandNames = ["buy", "buycrypto", "forceliquidate", "help", "liquidate",
        "portfolio", "price", "pricecrypto", "sell", "sellcrypto", "setbalance"];
    private readonly TradingDatabase store = new();
    private readonly DiscordSocketClient client = new();
    private readonly List<MessageProperties> replies = new();
    private readonly IInteractionContext context = Substitute.For<IInteractionContext>();
    private readonly InteractionService commands;
    private readonly ServiceProvider services;
    private readonly SlashCommandHandler handler;

    public SlashCommandTests()
    {
        this.commands = SlashCommandHandler.CreateService(this.client.Rest);
        this.services = new ServiceCollection()
            .AddSingleton<IFinDataClient, SampleFinDataClient>()
            .AddSingleton<IPortfolioService>(this.store.Service())
            .BuildServiceProvider();
        this.handler = new SlashCommandHandler(this.commands, this.services, NullLogger<SlashCommandHandler>.Instance);
        this.context.User.Id.Returns(42UL);
        this.context.User.Username.Returns("Trader");
        this.context.Client.TokenType.Returns(TokenType.Bot);
        var app = Substitute.For<IApplication>();
        app.Owner.Id.Returns(7UL);
        this.context.Client.GetApplicationInfoAsync().Returns(app);
    }

    public Task InitializeAsync() => this.handler.LoadAsync();

    Task IAsyncLifetime.DisposeAsync() => this.DisposeAsync().AsTask();

    public async ValueTask DisposeAsync()
    {
        this.commands.Dispose();
        await this.client.DisposeAsync();
        await this.services.DisposeAsync();
        this.store.Dispose();
    }

    [Fact]
    public void SlashCommandsIncludeTypedStockQuantitiesAndOptionalSells()
    {
        var schema = this.commands.SlashCommands.ToDictionary(c => c.Name);
        Assert.Equal(CommandNames, schema.Keys.Order());
        Assert.True(schema["buy"].Parameters[0].IsAutocomplete);
        Assert.Equal(ApplicationCommandOptionType.Integer, schema["buy"].Parameters[1].DiscordOptionType);
        Assert.True(schema["buy"].Parameters[1].IsRequired);
        Assert.False(schema["sell"].Parameters[1].IsRequired);
        Assert.False(schema["sellcrypto"].Parameters[1].IsRequired);
        Assert.Equal(ApplicationCommandOptionType.User, schema["portfolio"].Parameters[0].DiscordOptionType);
        Assert.True(schema["liquidate"].Parameters[0].IsRequired);
    }

    [Fact]
    public async Task NativeCommandsReachTheTradingServiceAndReturnDiscordReplies()
    {
        Assert.Contains("/buy", (await this.SendAsync("help")).Content.Value);
        Assert.Contains("TSLA", (await this.SendAsync("price", ("symbol", "tsla"))).Content.Value);
        Assert.Contains("Bought", (await this.SendAsync("buy", ("symbol", "TSLA"), ("quantity", 2L))).Content.Value);
        var saved = await this.store.LoadAsync();
        Assert.Equal(99_800m, saved.CashBalance);
        Assert.Equal(2m, Assert.Single(saved.Positions).Quantity);
        var response = await this.SendAsync("portfolio");
        Assert.Contains(response.Embed.Value.Fields, f => f.Name == "TSLA - Stock");
        await this.SendAsync("sell", ("symbol", "tsla"));
        Assert.Empty((await this.store.LoadAsync()).Positions);
    }

    [Fact]
    public async Task CryptoAcceptsFractionsAndRejectsInvalidTradesWithoutChanges()
    {
        var quote = await this.SendAsync("pricecrypto", ("symbol", "BTCUSD"), ("quantity", "0.125"));
        Assert.Contains("$5000.00", quote.Content.Value);
        await this.SendAsync("buycrypto", ("symbol", "BTCUSD"), ("quantity", "0.125"));
        Assert.Equal(95_000m, (await this.store.LoadAsync()).CashBalance);
        var invalid = await this.SendAsync("sellcrypto", ("symbol", "BTCUSD"), ("quantity", "0.15"));
        Assert.Contains("cannot sell", invalid.Content.Value);
        var invalidInput = await this.SendAsync("buycrypto", ("symbol", "BTCUSD"), ("quantity", "1,5"));
        Assert.Contains("decimal", invalidInput.Content.Value);
        var tooPrecise = await this.SendAsync("buycrypto", ("symbol", "BTCUSD"), ("quantity", "0.12345678901234567890123456789"));
        Assert.Contains("decimal", tooPrecise.Content.Value);
        Assert.Equal(0.125m, Assert.Single((await this.store.LoadAsync()).Positions).Quantity);
        await this.SendAsync("sellcrypto", ("symbol", "BTCUSD"));
        Assert.Equal(100_000m, (await this.store.LoadAsync()).CashBalance);
    }

    [Fact]
    public async Task SlowTradeAcknowledgesImmediatelyThenEditsTheSameResponse()
    {
        var acknowledged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var quote = new TaskCompletionSource<ISecurityPrice>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slowFeed = new TestQuotes((_, _) =>
        {
            requested.SetResult();
            return quote.Task;
        });
        await using var provider = new ServiceCollection()
            .AddSingleton<IFinDataClient>(slowFeed)
            .AddSingleton<IPortfolioService>(this.store.Service(slowFeed))
            .BuildServiceProvider();
        var handler = new SlashCommandHandler(this.commands, provider, NullLogger<SlashCommandHandler>.Instance);
        var command = this.CreateCommand("buy", ("symbol", "TSLA"), ("quantity", 2L));
        command.DeferAsync(true).Returns(acknowledged.Task);

        var pending = handler.HandleAsync(this.context);
        await command.Received(1).DeferAsync(true);
        Assert.False(requested.Task.IsCompleted);
        acknowledged.SetResult();
        await requested.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(this.replies);
        Assert.False(pending.IsCompleted);

        quote.SetResult(new StockQuote { Symbol = "TSLA", LatestPrice = 100m });
        await pending;
        Assert.Contains("Bought", Assert.Single(this.replies).Content.Value);
        await command.Received(1).ModifyOriginalResponseAsync(Arg.Any<Action<MessageProperties>>());
        Assert.DoesNotContain(command.ReceivedCalls(), call =>
            call.GetMethodInfo().Name is "RespondAsync" or "FollowupAsync");
    }

    [Fact]
    public async Task FailedOwnerLookupResolvesThePendingResponseWithoutLeakingDetails()
    {
        this.context.Client.GetApplicationInfoAsync().Returns(
            Task.FromException<IApplication>(new InvalidOperationException("private API details")));
        var response = await this.SendAsync("setbalance", ("user", this.context.User),
            ("balance", "500"), ("confirm", true));
        Assert.Contains("Unable to complete", response.Content.Value);
        Assert.DoesNotContain("private API details", response.Content.Value);
        using var db = this.store.CreateDbContext();
        Assert.Empty(db.Portfolios);
    }

    [Fact]
    public async Task FailedAcknowledgementPreventsTrade()
    {
        var command = this.CreateCommand("buy", ("symbol", "TSLA"), ("quantity", 2L));
        command.DeferAsync(true).Returns(Task.FromException(new TimeoutException()));
        await this.handler.HandleAsync(this.context);
        using var db = this.store.CreateDbContext();
        Assert.Empty(db.Portfolios);
    }

    [Fact]
    public async Task FailedReplyDoesNotReplayTrade()
    {
        var command = this.CreateCommand("buy", ("symbol", "TSLA"), ("quantity", 2L));
        command.ModifyOriginalResponseAsync(Arg.Any<Action<MessageProperties>>())
            .Returns(Task.FromException<IUserMessage>(new TimeoutException()));
        await this.handler.HandleAsync(this.context);
        await command.Received(1).DeferAsync(true);
        var saved = await this.store.LoadAsync();
        Assert.Equal(99_800m, saved.CashBalance);
        Assert.Equal(2m, Assert.Single(saved.Positions).Quantity);
    }

    [Fact]
    public async Task LiquidationRequiresConfirmationAndOwnerForAnotherPlayer()
    {
        var player = Substitute.For<IUser>();
        player.Id.Returns(42UL);
        await this.SendAsync("buy", ("symbol", "TSLA"), ("quantity", 2L));
        var cancelled = await this.SendAsync("liquidate", ("confirm", false));
        Assert.Contains("Cancelled", cancelled.Content.Value);
        var denied = await this.SendAsync("forceliquidate", ("user", player), ("confirm", true));
        Assert.Contains("owner", denied.Content.Value);
        Assert.Single((await this.store.LoadAsync()).Positions);
        await this.SendAsync("liquidate", ("confirm", true));
        Assert.Empty((await this.store.LoadAsync()).Positions);

        await this.SendAsync("buy", ("symbol", "TSLA"), ("quantity", 1L));
        this.context.User.Id.Returns(7UL);
        await this.SendAsync("forceliquidate", ("user", player), ("confirm", true));
        Assert.Empty((await this.store.LoadAsync()).Positions);
    }

    [Fact]
    public async Task AdminActionsCheckOwnerAndConfirmationBeforeChangingCash()
    {
        var player = Substitute.For<IUser>();
        player.Id.Returns(42UL);
        await this.SendAsync("portfolio");
        var denied = await this.SendAsync("setbalance", ("user", player), ("balance", "500"), ("confirm", true));
        Assert.Contains("owner", denied.Content.Value);
        this.context.User.Id.Returns(7UL);
        var cancelled = await this.SendAsync("setbalance", ("user", player), ("balance", "500"), ("confirm", false));
        Assert.Contains("Cancelled", cancelled.Content.Value);
        Assert.Equal(100_000m, (await this.store.LoadAsync()).CashBalance);
        await this.SendAsync("setbalance", ("user", player), ("balance", "500"), ("confirm", true));
        Assert.Equal(500m, (await this.store.LoadAsync()).CashBalance);
    }

    private async Task<MessageProperties> SendAsync(string name, params (string Name, object Value)[] args)
    {
        var slash = this.CreateCommand(name, args);
        this.replies.Clear();
        await this.handler.HandleAsync(this.context);
        await slash.Received(1).DeferAsync(ephemeral: name is not ("price" or "pricecrypto"));
        return Assert.Single(this.replies);
    }

    private ISlashCommandInteraction CreateCommand(string name, params (string Name, object Value)[] args)
    {
        var command = Substitute.For<ISlashCommandInteraction>();
        command.Data.Name.Returns(name);
        var options = args.Select(arg =>
        {
            var option = Substitute.For<IApplicationCommandInteractionDataOption>();
            option.Name.Returns(arg.Name);
            option.Type.Returns(arg.Value switch
            {
                long => ApplicationCommandOptionType.Integer,
                bool => ApplicationCommandOptionType.Boolean,
                IUser => ApplicationCommandOptionType.User,
                _ => ApplicationCommandOptionType.String
            });
            option.Value.Returns(arg.Value);
            return option;
        }).ToArray();
        command.Data.Options.Returns(options);
        command.ModifyOriginalResponseAsync(Arg.Any<Action<MessageProperties>>()).Returns(call =>
        {
            var message = new MessageProperties();
            call.Arg<Action<MessageProperties>>()(message);
            this.replies.Add(message);
            return Task.FromResult<IUserMessage>(null);
        });
        this.context.Interaction.Returns(command);
        return command;
    }
}
