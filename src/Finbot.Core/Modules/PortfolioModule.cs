namespace Finbot.Core.Modules;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Commands;
using Finbot.Core.Models;
using Finbot.Core.Portfolios;
using Finbot.Data.Models;
using Microsoft.Extensions.Logging;

public class PortfolioModule : ModuleBase<SocketCommandContext>
{
    private readonly IPortfolioService portfolioManager;
    private readonly ILogger<PortfolioModule> logger;

    public PortfolioModule(IPortfolioService portfolioManager, ILogger<PortfolioModule> logger)
    {
        this.portfolioManager = portfolioManager;
        this.logger = logger;
    }

    [Command("portfolio")]
    [Alias("pf")]
    [Summary("View your or someone else's portfolio")]
    public async Task ViewPortfolio(IUser user = null)
    {
        user ??= this.Context.Message.Author;

        var portfolio = await this.portfolioManager.GetPortfolioAsync(user.Id);
        var embed = BuildPortfolioEmbed(user.Username, portfolio);
        this.logger.LogInformation("{User} viewed the portfolio of {Owner}", this.Context.User.Username, user.Username);
        await this.ReplyAsync(null, false, embed);
    }

    public static Embed BuildPortfolioEmbed(string username, Portfolio portfolio)
    {
        var fields = portfolio.Positions
            .Select(p => new EmbedFieldBuilder()
                    .WithName($"{p.Symbol} - {p.SecurityType}")
                    .WithValue(p.Valuation))
            .ToList();

        var totals = portfolio.MarketValue is decimal value && portfolio.UnrealizedPnL is decimal pnl
            ? $"**Market Value: {value:C}** - Unrealized PnL: {pnl:C}"
            : "Portfolio totals unavailable.";

        return new EmbedBuilder()
            .WithTitle($"{username}'s Portfolio")
            .WithColor(Color.Gold)
            .WithFields(fields)
            .AddField("Cash", $"{portfolio.CashBalance:C}")
            .AddField("Totals", totals)
            .Build();
    }

    [Command("buy")]
    [Alias("b")]
    [Summary("Buy stock E.g !buy TSLA 10")]
    public async Task StockBuy(string symbol, int quantity)
    {
        var trade = new Trade()
        {
            Quantity = quantity,
            Symbol = symbol,
            SecurityType = SecurityType.Stock
        };

        var result = await this.portfolioManager.MarketBuy(this.Context.Message.Author.Id, trade);

        var msg = $"Stock buy trade executed for *{quantity}* shares of *{result.Symbol}* at *{PricingModule.Dollars(result.Price)}*";

        this.logger.LogInformation($"{this.Context.User.Username} - {msg}");

        await this.ReplyAsync($":money_with_wings: {msg}");
    }

    [Command("buycrypto")]
    [Alias("bc")]
    [Summary("Buy crypto E.g !buycrypto BTCUSD 0.25")]
    public async Task CryptoBuy(string symbol, decimal quantity)
    {
        var trade = new Trade()
        {
            Quantity = quantity,
            Symbol = symbol,
            SecurityType = SecurityType.Crypto
        };

        var result = await this.portfolioManager.MarketBuy(this.Context.Message.Author.Id, trade);

        var msg = $"Crypto buy trade executed for *{quantity}* of *{result.Symbol}* at *{PricingModule.Dollars(result.Price)}*";

        this.logger.LogInformation($"{this.Context.User.Username} - {msg}");

        await this.ReplyAsync($":money_with_wings: {msg}");
    }

    [Command("sell")]
    [Summary("Sell stock. E.g. !sell TSLA 10")]
    public async Task StockSell(string symbol, int? quantity = null)
    {
        var trade = new Trade()
        {
            Quantity = quantity,
            Symbol = symbol,
            SecurityType = SecurityType.Stock
        };

        var result = await this.portfolioManager.MarketSell(this.Context.Message.Author.Id, trade);

        var msg = $"Stock sell trade executed for *{quantity?.ToString() ?? "all"}* of *{result.Symbol}* at *{PricingModule.Dollars(result.Price)}*";

        this.logger.LogInformation($"{this.Context.User.Username} - {msg}");

        await this.ReplyAsync($":money_with_wings: {msg}");
    }

    [Command("sellcrypto")]
    [Alias("sc")]
    [Summary("Sell crypto. E.g. !sellcrypto BTCUSD 10")]
    public async Task CryptoSell(string symbol, decimal? quantity = null)
    {
        var trade = new Trade()
        {
            Quantity = quantity,
            Symbol = symbol,
            SecurityType = SecurityType.Crypto
        };

        var result = await this.portfolioManager.MarketSell(this.Context.Message.Author.Id, trade);

        var msg = $"Crypto sell trade executed for *{quantity?.ToString() ?? "all"}* of *{result.Symbol}* at *{PricingModule.Dollars(result.Price)}*";

        this.logger.LogInformation($"{this.Context.User.Username} - {msg}");

        await this.ReplyAsync($":money_with_wings: {msg}");
    }

    [Command("liquidate")]
    [Alias("sellall")]
    [Summary("Sells all your securites and closes all positions.")]
    public async Task Liquidate()
    {
        var mv = await this.portfolioManager.Liquidate(this.Context.Message.Author.Id);

        this.logger.LogInformation($"{this.Context.User.Username} liquidated own portfolio for {mv}");

        await this.ReplyAsync($"You sold everything you had for **{PricingModule.Dollars(mv)}**");
    }

    [Command("liquidate")]
    [Alias("sellall")]
    [Summary("Sells all a user's securites and closes all positions.")]
    [RequireOwner(ErrorMessage = "Only bot owner can force liquidate")]
    public async Task Liquidate(IUser user)
    {
        var mv = await this.portfolioManager.Liquidate(user.Id);

        this.logger.LogInformation($"{this.Context.User.Username} liquidated {user.Username}'s portfolio for {mv}");

        await this.ReplyAsync($"{user.Username} was forced to sell everything for **{PricingModule.Dollars(mv)}**");
    }

    [Command("setbalance")]
    [Alias("sb")]
    [RequireOwner(ErrorMessage = "Only bot owner can set balance")]
    public async Task SetBalance(IUser user, decimal balance)
    {
        await this.portfolioManager.SetBalance(user.Id, balance);

        var msg = $"Set {user.Username}'s cash balance to **{balance:C}**";

        this.logger.LogInformation($"{this.Context.User.Username} - {msg}");

        var embed = new EmbedBuilder()
            .WithTitle("Balance Update")
            .WithColor(Color.Blue)
            .WithDescription($":moneybag: {msg}")
            .Build();

        await this.ReplyAsync("", false, embed);
    }
}
