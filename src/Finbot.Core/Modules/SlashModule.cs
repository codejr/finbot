namespace Finbot.Core.Modules;
using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Discord;
using Discord.Interactions;
using Finbot.Core.IEX;
using Finbot.Core.Models;
using Finbot.Core.Portfolios;
using Finbot.Data.Models;
using Microsoft.Extensions.DependencyInjection;

public sealed class SlashModule(IFinDataClient prices, IPortfolioService portfolios) : InteractionModuleBase
{
    private const string StockSymbol = "Stock ticker, for example TSLA";
    private const string CryptoSymbol = "Cryptocurrency pair, for example BTCUSD";

    [SlashCommand("help", "Show Finbot commands and how to trade.")]
    public Task HelpAsync() => this.ReplyAsync(
        (prices is SampleFinDataClient ? "**Fixed sample prices** · AAPL, TSLA, BTCUSD, ETHUSD\n" : "") +
        "**Stocks** · `/price`, `/buy`, `/sell` use whole shares.\n" +
        "**Crypto** · `/pricecrypto`, `/buycrypto`, `/sellcrypto` accept fractions such as `0.125`.\n" +
        "Omit the quantity to sell a whole position. Use `/portfolio` to see holdings and `/liquidate` to close them all.\n" +
        "**Bot owner** · `/setbalance`, `/forceliquidate`.\n" +
        "Price quotes are public. Other slash replies are private.");

    [SlashCommand("price", "Check the price of a stock.")]
    public Task StockPriceAsync(
        [Summary(description: StockSymbol), Autocomplete(typeof(SymbolAutocomplete))] string symbol,
        [Summary(description: "Whole shares, defaults to one"), MinValue(1), MaxValue(int.MaxValue)] int quantity = 1) =>
        this.PriceAsync(SecurityType.Stock, symbol, quantity);

    [SlashCommand("pricecrypto", "Check the price of a cryptocurrency pair.")]
    public Task CryptoPriceAsync(
        [Summary(description: CryptoSymbol), Autocomplete(typeof(SymbolAutocomplete))] string symbol,
        [Summary(description: "Amount, for example 0.125")] string quantity = "1") =>
        this.PriceAsync(SecurityType.Crypto, symbol, ParseDecimal(quantity));

    [SlashCommand("buy", "Buy whole shares of a stock with virtual cash.")]
    public Task StockBuyAsync(
        [Summary(description: StockSymbol), Autocomplete(typeof(SymbolAutocomplete))] string symbol,
        [Summary(description: "Whole shares to buy"), MinValue(1), MaxValue(int.MaxValue)] int quantity) =>
        this.TradeAsync(SecurityType.Stock, symbol, quantity, buy: true);

    [SlashCommand("buycrypto", "Buy cryptocurrency with virtual cash.")]
    public Task CryptoBuyAsync(
        [Summary(description: CryptoSymbol), Autocomplete(typeof(SymbolAutocomplete))] string symbol,
        [Summary(description: "Amount, for example 0.125")] string quantity) =>
        this.TradeAsync(SecurityType.Crypto, symbol, ParseDecimal(quantity), buy: true);

    [SlashCommand("sell", "Sell whole shares of a stock. Omit quantity to sell the whole position.")]
    public Task StockSellAsync(
        [Summary(description: StockSymbol), Autocomplete(typeof(SymbolAutocomplete))] string symbol,
        [Summary(description: "Whole shares to sell. Leave blank to sell all."), MinValue(1), MaxValue(int.MaxValue)] int? quantity = null) =>
        this.TradeAsync(SecurityType.Stock, symbol, quantity, buy: false);

    [SlashCommand("sellcrypto", "Sell cryptocurrency. Omit quantity to sell the whole position.")]
    public Task CryptoSellAsync(
        [Summary(description: CryptoSymbol), Autocomplete(typeof(SymbolAutocomplete))] string symbol,
        [Summary(description: "Amount, for example 0.125. Leave blank to sell all.")] string quantity = null) =>
        this.TradeAsync(SecurityType.Crypto, symbol, quantity == null ? null : ParseDecimal(quantity), buy: false);

    [SlashCommand("portfolio", "View your portfolio or another player's portfolio.")]
    public async Task PortfolioAsync([Summary(description: "Leave blank to view your own portfolio")] IUser user = null)
    {
        user ??= this.Context.User;
        var portfolio = await portfolios.GetPortfolioAsync(user.Id);
        await this.ModifyOriginalResponseAsync(message =>
            message.Embed = PortfolioModule.BuildPortfolioEmbed(user.Username, portfolio));
    }

    [SlashCommand("liquidate", "Close all of your positions. Choose True to confirm.")]
    public Task LiquidateAsync([Summary(description: "Sell all of your holdings?")] bool confirm) =>
        this.LiquidateAsync(this.Context.User, confirm);

    [RequireOwner]
    [SlashCommand("forceliquidate", "Bot owner only. Close another player's positions. Choose True to confirm.")]
    public Task ForceLiquidateAsync([Summary(description: "Player whose positions to close")] IUser user,
        [Summary(description: "Sell all of this player's holdings?")] bool confirm) =>
        this.LiquidateAsync(user, confirm);

    [RequireOwner]
    [SlashCommand("setbalance", "Bot owner only. Replace a player's virtual cash balance. Choose True to confirm.")]
    public async Task SetBalanceAsync([Summary(description: "Player whose balance to change")] IUser user,
        [Summary(description: "New cash balance in virtual dollars")] string balance,
        [Summary(description: "Replace this player's cash balance?")] bool confirm)
    {
        RequireConfirmation(confirm);
        var amount = ParseDecimal(balance);
        await portfolios.SetBalance(user.Id, amount);
        await this.ReplyAsync($"Set {user.Username}'s cash balance to {PricingModule.Dollars(amount)}.");
    }

    private async Task LiquidateAsync(IUser user, bool confirm)
    {
        RequireConfirmation(confirm);
        var proceeds = await portfolios.Liquidate(user.Id);
        await this.ReplyAsync($"Sold all of {user.Username}'s holdings for {PricingModule.Dollars(proceeds)}.");
    }

    private async Task PriceAsync(SecurityType type, string symbol, decimal quantity)
    {
        var quote = await prices.GetQuoteAsync(new Instrument(type, symbol));
        await this.ReplyAsync(PricingModule.FormatPrice(quote, quantity));
    }

    private async Task TradeAsync(SecurityType type, string symbol, decimal? quantity, bool buy)
    {
        var trade = new Trade { SecurityType = type, Symbol = symbol, Quantity = quantity };
        var fill = buy
            ? await portfolios.MarketBuy(this.Context.User.Id, trade)
            : await portfolios.MarketSell(this.Context.User.Id, trade);
        var amount = quantity?.ToString(CultureInfo.InvariantCulture) ?? "all of";
        await this.ReplyAsync($"{(buy ? "Bought" : "Sold")} {amount} {fill.Symbol} at {PricingModule.Dollars(fill.Price)} per unit.");
    }

    private Task<IUserMessage> ReplyAsync(string text) =>
        SlashCommandHandler.EditResponseAsync(this.Context.Interaction, text);

    private static void RequireConfirmation(bool confirm)
    {
        if (!confirm)
        {
            throw new TradingException("Cancelled. Choose True to confirm this action.");
        }
    }

    // Discord number options are doubles. Parse text so small crypto amounts stay exact.
    private static decimal ParseDecimal(string value)
    {
        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var result) ||
            value.TrimStart('0').Count(char.IsAsciiDigit) > 28)
        {
            throw new TradingException("Enter a nonnegative decimal with up to 28 digits, for example 0.125.");
        }

        return result;
    }
}

public sealed class SymbolAutocomplete : AutocompleteHandler
{
    public override Task<AutocompletionResult> GenerateSuggestionsAsync(IInteractionContext context,
        IAutocompleteInteraction autocompleteInteraction, IParameterInfo parameter, IServiceProvider services)
    {
        if (services.GetRequiredService<IFinDataClient>() is not SampleFinDataClient)
        {
            return Task.FromResult(AutocompletionResult.FromSuccess());
        }

        var type = autocompleteInteraction.Data.CommandName.EndsWith("crypto", StringComparison.Ordinal)
            ? SecurityType.Crypto : SecurityType.Stock;
        var prefix = autocompleteInteraction.Data.Current.Value?.ToString()?.Trim() ?? "";
        var suggestions = SampleFinDataClient.Symbols(type)
            .Where(s => s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(s => new AutocompleteResult(s, s));
        return Task.FromResult(AutocompletionResult.FromSuccess(suggestions));
    }
}
