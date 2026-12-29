namespace Finbot.Core.Modules;
using System.Threading.Tasks;
using Discord.Commands;
using Finbot.Core.IEX;
using Finbot.Core.Models;
using Finbot.Data.Models;

public class PricingModule : ModuleBase<SocketCommandContext>
{
    private readonly IFinDataClient finDataClient;

    public PricingModule(IFinDataClient finDataClient) => this.finDataClient = finDataClient;

    // Show sub-cent execution prices without suggesting that cheap assets are free.
    internal static string Dollars(decimal amount) => $"${amount:0.00##########################}";

    internal static string FormatPrice(Quote quote, decimal quantity) =>
        $":moneybag: Price for {quantity} of **{quote.Symbol}** at **{Dollars(quote.ValueFor(quantity))}**";

    [Command("price")]
    [Alias("p")]
    [Summary("Checks the price of a stock. E.g. !price TSLA")]
    [Remarks("`!price [Symbol]`")]
    public async Task StockPriceAsync(string symbol, int quantity = 1)
    {
        var quote = await this.finDataClient.GetQuoteAsync(new Instrument(SecurityType.Stock, symbol));

        await this.ReplyAsync(FormatPrice(quote, quantity));
    }

    [Command("pricecrypto")]
    [Alias("pc")]
    [Summary("Checks the price of a cryptocurrency. Note crypto listings usually include currency at the end. E.g. !pricecrypto BTCUSD")]
    [Remarks("`!pricecrypto [Symbol]`")]
    public async Task CryptoPriceAsync(string symbol, decimal quantity = 1.0m)
    {
        var quote = await this.finDataClient.GetQuoteAsync(new Instrument(SecurityType.Crypto, symbol));

        await this.ReplyAsync(FormatPrice(quote, quantity));
    }
}
