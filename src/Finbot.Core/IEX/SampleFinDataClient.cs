namespace Finbot.Core.IEX;
using System;
using System.Threading.Tasks;
using Finbot.Core.IEX.Models;

/// <summary>Fixed quotes for local development without a market data account.</summary>
public sealed class SampleFinDataClient : IFinDataClient
{
    public Task<ISecurityPrice> GetPriceAsync(string symbol)
    {
        var ticker = symbol.ToUpperInvariant();
        var price = ticker switch
        {
            "AAPL" => 150m,
            "TSLA" => 100m,
            _ => throw new ArgumentException("Sample stocks are AAPL and TSLA.", nameof(symbol))
        };

        return Task.FromResult<ISecurityPrice>(new StockQuote { Symbol = ticker, LatestPrice = price });
    }

    public Task<ISecurityPrice> GetCryptoPriceAsync(string symbol)
    {
        var ticker = symbol.ToUpperInvariant();
        var price = ticker switch
        {
            "BTCUSD" => 40_000m,
            "ETHUSD" => 2_000m,
            _ => throw new ArgumentException("Sample crypto pairs are BTCUSD and ETHUSD.", nameof(symbol))
        };

        return Task.FromResult<ISecurityPrice>(new CryptoPriceResult { Symbol = ticker, Price = price });
    }
}
