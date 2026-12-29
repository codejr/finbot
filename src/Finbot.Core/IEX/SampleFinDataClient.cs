namespace Finbot.Core.IEX;
using System.Threading.Tasks;
using Finbot.Core.IEX.Models;
using Finbot.Core.Portfolios;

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
            _ => throw new TradingException("Sample stocks are AAPL and TSLA.")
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
            _ => throw new TradingException("Sample crypto pairs are BTCUSD and ETHUSD.")
        };

        return Task.FromResult<ISecurityPrice>(new CryptoPriceResult { Symbol = ticker, Price = price });
    }
}
