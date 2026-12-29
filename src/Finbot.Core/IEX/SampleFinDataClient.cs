namespace Finbot.Core.IEX;
using System.Collections.Generic;
using System.Threading.Tasks;
using Finbot.Core.IEX.Models;
using Finbot.Core.Portfolios;
using Finbot.Data.Models;

/// <summary>Fixed quotes for local development without a market data account.</summary>
public sealed class SampleFinDataClient : IFinDataClient
{
    private static readonly Dictionary<string, decimal> Stocks = new() { ["AAPL"] = 150m, ["TSLA"] = 100m };
    private static readonly Dictionary<string, decimal> Crypto = new() { ["BTCUSD"] = 40_000m, ["ETHUSD"] = 2_000m };

    internal static IEnumerable<string> Symbols(SecurityType type) =>
        type == SecurityType.Stock ? Stocks.Keys : Crypto.Keys;

    public Task<ISecurityPrice> GetPriceAsync(string symbol)
    {
        var ticker = symbol.ToUpperInvariant();
        if (!Stocks.TryGetValue(ticker, out var price))
        {
            throw new TradingException("Sample stocks are AAPL and TSLA.");
        }

        return Task.FromResult<ISecurityPrice>(new StockQuote { Symbol = ticker, LatestPrice = price });
    }

    public Task<ISecurityPrice> GetCryptoPriceAsync(string symbol)
    {
        var ticker = symbol.ToUpperInvariant();
        if (!Crypto.TryGetValue(ticker, out var price))
        {
            throw new TradingException("Sample crypto pairs are BTCUSD and ETHUSD.");
        }

        return Task.FromResult<ISecurityPrice>(new CryptoPriceResult { Symbol = ticker, Price = price });
    }
}
