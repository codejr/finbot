namespace Finbot.Tests;
using System;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Finbot.Core.IEX.Models;
using Finbot.Core.Models;
using Finbot.Core.Modules;
using Finbot.Core.Portfolios;
using Finbot.Data.Models;
using Xunit;

public sealed class QuoteFailureTests
{
    private static readonly Trade Stock = new() { Symbol = "TSLA", Quantity = 1, SecurityType = SecurityType.Stock };
    private static readonly Trade Coin = new() { Symbol = "BTCUSD", Quantity = 0.01m, SecurityType = SecurityType.Crypto };

    [Theory]
    [InlineData("missing")]
    [InlineData("missing price")]
    [InlineData("zero")]
    [InlineData("negative")]
    [InlineData("wrong symbol")]
    [InlineData("missing symbol")]
    [InlineData("wrong asset")]
    [InlineData("outage")]
    [InlineData("timeout")]
    [InlineData("malformed")]
    public async Task BadQuotesCannotChangeARealAccount(string failure)
    {
        using var store = new TradingDatabase(useFile: true);
        await store.Service().MarketBuy(1, Stock);
        var client = new TestQuotes((_, _) => Task.FromResult<ISecurityPrice>(failure switch
        {
            "missing" => null,
            "missing price" => new StockQuote { Symbol = "TSLA" },
            "zero" => new StockQuote { Symbol = "TSLA", LatestPrice = 0 },
            "negative" => new StockQuote { Symbol = "TSLA", LatestPrice = -1 },
            "wrong symbol" => new StockQuote { Symbol = "AAPL", LatestPrice = 10 },
            "missing symbol" => new StockQuote { LatestPrice = 10 },
            "wrong asset" => new CryptoPriceResult { Symbol = "TSLA", Price = 10 },
            "outage" => throw new HttpRequestException("Provider unavailable"),
            "timeout" => throw new TaskCanceledException("Timeout"),
            "malformed" => throw new JsonException("Invalid price"),
            _ => throw new InvalidOperationException()
        }));

        var service = store.Service(client);
        await Assert.ThrowsAsync<TradingException>(() => service.MarketBuy(1, Stock));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketSell(1, Stock));
        await Assert.ThrowsAsync<TradingException>(() => service.Liquidate(1));
        var saved = await store.LoadAsync();
        Assert.Equal(99_900m, saved.CashBalance);
        var holding = Assert.Single(saved.Positions);
        Assert.Equal(1m, holding.Quantity);
        Assert.Equal(100m, holding.AveragePrice);
    }

    [Fact]
    public async Task PartialOutageSuppressesTotalsAndBlocksLiquidationButNotAnUnrelatedSale()
    {
        using var store = new TradingDatabase(useFile: true);
        await store.Service().MarketBuy(1, Stock);
        await store.Service().MarketBuy(1, Coin);
        var service = store.Service(new TestQuotes((type, symbol) => Task.FromResult<ISecurityPrice>(
            type == SecurityType.Crypto ? null : new StockQuote { Symbol = symbol, LatestPrice = 175m })));

        var view = await service.GetPortfolioAsync(1);
        Assert.Equal(175m, view.Positions.Single(p => p.SecurityType == SecurityType.Stock).MarketValue);
        var missing = view.Positions.Single(p => p.SecurityType == SecurityType.Crypto);
        Assert.Null(missing.MarketValue);
        Assert.Null(missing.UnrealizedPnl);
        Assert.Null(view.MarketValue);
        Assert.Null(view.UnrealizedPnL);
        Assert.Contains("Price unavailable", view.ToString());
        Assert.Contains("Total Market Value: Unavailable", view.ToString());
        var fields = PortfolioModule.BuildPortfolioEmbed("Player", view).Fields;
        Assert.Equal("Price unavailable", fields.Single(f => f.Name == "BTCUSD - Crypto").Value);
        Assert.Equal("Portfolio totals unavailable.", fields.Single(f => f.Name == "Totals").Value);

        var error = await Assert.ThrowsAsync<TradingException>(() => service.Liquidate(1));
        Assert.Contains("BTCUSD", error.Message);
        var saved = await store.LoadAsync();
        Assert.Equal(99_500m, saved.CashBalance);
        Assert.Equal(2, saved.Positions.Count);
        Assert.Equal(100m, saved.Positions.Single(p => p.SecurityType == SecurityType.Stock).LatestPrice);
        Assert.Equal(40_000m, saved.Positions.Single(p => p.SecurityType == SecurityType.Crypto).LatestPrice);

        await service.MarketSell(1, Stock);
        Assert.Equal(99_675m, (await store.LoadAsync()).CashBalance);
    }
}
