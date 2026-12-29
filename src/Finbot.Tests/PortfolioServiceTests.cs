namespace Finbot.Tests;
using System;
using System.Linq;
using System.Threading.Tasks;
using Finbot.Core.IEX.Models;
using Finbot.Core.Models;
using Finbot.Core.Portfolios;
using Finbot.Data.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

public sealed class PortfolioServiceTests : IDisposable
{
    private const ulong UserId = 42;
    private readonly TradingDatabase store = new();

    public void Dispose() => this.store.Dispose();

    private static Trade Stock(decimal? quantity, string symbol = "TSLA") =>
        new() { Symbol = symbol, Quantity = quantity, SecurityType = SecurityType.Stock };

    private static Trade Crypto(decimal? quantity, string symbol = "BTCUSD") =>
        new() { Symbol = symbol, Quantity = quantity, SecurityType = SecurityType.Crypto };

    [Fact]
    public async Task FirstVisitCreatesOnePortfolioAndLaterVisitsKeepItsBalance()
    {
        var service = this.store.Service();
        var first = await service.GetPortfolioAsync(UserId);
        Assert.Equal("42", first.DiscordUserId);
        Assert.Equal(100_000m, first.CashBalance);
        Assert.Equal(100_000m, first.MarketValue);
        Assert.Equal(0m, first.UnrealizedPnL);

        await service.SetBalance(UserId, 500m);
        var next = await service.GetPortfolioAsync(UserId);
        Assert.NotSame(first, next);
        Assert.Equal(first.PortfolioId, next.PortfolioId);
        Assert.Equal(500m, next.CashBalance);
        Assert.Equal(0m, next.UnrealizedPnL);
        Assert.Equal(next.PortfolioId, (await this.store.LoadAsync()).PortfolioId);
    }

    [Fact]
    public async Task BuysAtDifferentPricesUpdateOnePositionAtWeightedCost()
    {
        var fill = await this.store.Service().MarketBuy(UserId, Stock(3, " tsLa "));
        Assert.Equal("TSLA", fill.Symbol);
        Assert.Equal(100m, fill.Price);
        var first = await this.store.LoadAsync();
        Assert.Equal(99_700m, first.CashBalance);
        Assert.Equal(3m, Assert.Single(first.Positions).Quantity);
        Assert.Equal(0m, first.UnrealizedPnL);

        var second = await this.store.Service(TestQuotes.Stock(140m)).MarketBuy(UserId, Stock(1));
        Assert.Equal(140m, second.Price);
        var updated = await this.store.LoadAsync();
        Assert.Equal(99_560m, updated.CashBalance);
        var position = Assert.Single(updated.Positions);
        Assert.Equal(4m, position.Quantity);
        Assert.Equal(110m, position.AveragePrice);
        Assert.Equal(120m, updated.UnrealizedPnL);
    }

    [Fact]
    public async Task PartialSaleKeepsCostBasisAndOmittedQuantitySellsRemainder()
    {
        var service = this.store.Service();
        await service.MarketBuy(UserId, Stock(3));
        var fill = await service.MarketSell(UserId, Stock(1, "tsla"));
        Assert.Equal(100m, fill.Price);

        var partial = await this.store.LoadAsync();
        Assert.Equal(99_800m, partial.CashBalance);
        var remaining = Assert.Single(partial.Positions);
        Assert.Equal(2m, remaining.Quantity);
        Assert.Equal(100m, remaining.AveragePrice);

        await this.store.Service(TestQuotes.Stock(125m)).MarketSell(UserId, Stock(null));
        var closed = await this.store.LoadAsync();
        Assert.Empty(closed.Positions);
        Assert.Equal(100_050m, closed.CashBalance);
    }

    [Fact]
    public async Task LiquidationClosesStockAndFractionalCryptoHoldings()
    {
        var service = this.store.Service();
        await service.MarketBuy(UserId, Stock(2, "AAPL"));
        var fill = await service.MarketBuy(UserId, Crypto(0.125m));
        Assert.Equal(40_000m, fill.Price);

        var open = await this.store.LoadAsync();
        Assert.Equal(94_700m, open.CashBalance);
        Assert.Equal(0.125m, Assert.Single(open.Positions, p => p.SecurityType == SecurityType.Crypto).Quantity);

        Assert.Equal(5_300m, await service.Liquidate(UserId));
        var closed = await this.store.LoadAsync();
        Assert.Empty(closed.Positions);
        Assert.Equal(100_000m, closed.CashBalance);
    }

    [Fact]
    public async Task ExactBalanceCanBeSpentButOneExtraShareCannot()
    {
        var service = this.store.Service();
        await service.GetPortfolioAsync(UserId);
        await Assert.ThrowsAsync<TradingException>(() => service.MarketBuy(UserId, Stock(1001)));
        var unchanged = await this.store.LoadAsync();
        Assert.Equal(100_000m, unchanged.CashBalance);
        Assert.Empty(unchanged.Positions);

        await service.MarketBuy(UserId, Stock(1000));
        var spent = await this.store.LoadAsync();
        Assert.Equal(0m, spent.CashBalance);
        Assert.Equal(1000m, Assert.Single(spent.Positions).Quantity);
        await Assert.ThrowsAsync<TradingException>(() => service.SetBalance(UserId, -1m));
        Assert.Equal(0m, (await this.store.LoadAsync()).CashBalance);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task RejectNonpositiveQuantities(int quantity)
    {
        var service = this.store.Service();
        await service.MarketBuy(UserId, Stock(1));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketBuy(UserId, Stock(quantity)));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketSell(UserId, Stock(quantity)));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketBuy(UserId, Crypto(quantity)));
        var unchanged = await this.store.LoadAsync();
        Assert.Equal(99_900m, unchanged.CashBalance);
        Assert.Equal(1m, Assert.Single(unchanged.Positions).Quantity);
    }

    [Fact]
    public async Task RejectInvalidOrdersWithoutCreatingOrChangingHoldings()
    {
        var service = this.store.Service();
        await Assert.ThrowsAsync<TradingException>(() => service.MarketBuy(UserId, Stock(null)));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketBuy(UserId, Stock(0.5m)));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketBuy(UserId, Stock(1, "  ")));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketBuy(UserId, Stock(1, "UNKNOWN")));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketSell(UserId, Stock(null)));

        using var db = this.store.CreateDbContext();
        Assert.Empty(await db.Portfolios.ToListAsync());
        await service.MarketBuy(UserId, Stock(1));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketSell(UserId, Stock(0.5m)));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketSell(UserId, Stock(2)));
        var unchanged = await this.store.LoadAsync();
        Assert.Equal(99_900m, unchanged.CashBalance);
        Assert.Equal(1m, Assert.Single(unchanged.Positions).Quantity);
    }

    [Fact]
    public async Task RepeatedFractionalTradesPreserveSubcentCash()
    {
        var service = this.store.Service();
        for (var i = 0; i < 10; i++)
        {
            await service.MarketBuy(UserId, Crypto(0.00000001m));
        }

        var open = await this.store.LoadAsync();
        Assert.Equal(99_999.996m, open.CashBalance);
        Assert.Equal(0.0000001m, Assert.Single(open.Positions).Quantity);
        Assert.Equal(0m, open.UnrealizedPnL);
        await service.MarketSell(UserId, Crypto(0.0000001m));
        Assert.Equal(100_000m, (await this.store.LoadAsync()).CashBalance);
    }

    [Fact]
    public async Task UnrepresentableDebitCannotCreateAFreeHolding()
    {
        var service = this.store.Service(TestQuotes.Stock(0.0000000000000000000000000001m));
        await service.GetPortfolioAsync(UserId);
        await Assert.ThrowsAsync<TradingException>(() => service.MarketBuy(UserId, Stock(1)));
        Assert.Empty((await this.store.LoadAsync()).Positions);
    }

    [Fact]
    public async Task FractionalOrdersRespectTheLastCentAndAnOmittedSellClosesThePosition()
    {
        var service = this.store.Service();
        await service.SetBalance(UserId, 100m);
        await Assert.ThrowsAsync<TradingException>(() => service.MarketBuy(UserId, Crypto(0.00250025m)));
        var rejected = await this.store.LoadAsync();
        Assert.Equal(100m, rejected.CashBalance);
        Assert.Empty(rejected.Positions);

        await service.MarketBuy(UserId, Crypto(0.0025m));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketSell(UserId, Crypto(0)));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketSell(UserId, Crypto(-0.001m)));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketSell(UserId, Crypto(0.00250001m)));
        Assert.Equal(0m, (await this.store.LoadAsync()).CashBalance);
        await service.MarketSell(UserId, Crypto(0.0001m));
        var partial = await this.store.LoadAsync();
        Assert.Equal(4m, partial.CashBalance);
        Assert.Equal(0.0024m, Assert.Single(partial.Positions).Quantity);
        await service.MarketSell(UserId, Crypto(null));
        var closed = await this.store.LoadAsync();
        Assert.Equal(100m, closed.CashBalance);
        Assert.Empty(closed.Positions);
    }

    [Fact]
    public async Task ZeroValueAfterMultiplicationCannotCreateOrCloseAHolding()
    {
        var tooSmall = this.store.Service(TestQuotes.Returning(new CryptoPriceResult
        {
            Symbol = "BTCUSD", Price = 0.0000000000000000000000000001m
        }));
        await this.store.Service().MarketBuy(UserId, Crypto(0.001m));
        await Assert.ThrowsAsync<TradingException>(() => tooSmall.MarketBuy(UserId, Crypto(0.001m)));
        await Assert.ThrowsAsync<TradingException>(() => tooSmall.MarketSell(UserId, Crypto(null)));
        await Assert.ThrowsAsync<TradingException>(() => tooSmall.Liquidate(UserId));
        Assert.Null((await tooSmall.GetPortfolioAsync(UserId)).MarketValue);
        var saved = await this.store.LoadAsync();
        Assert.Equal(99_960m, saved.CashBalance);
        Assert.Equal(0.001m, Assert.Single(saved.Positions).Quantity);
    }

    [Fact]
    public async Task OutOfRangeValuesLeaveCashAndHoldingsIntact()
    {
        await this.store.Service().MarketBuy(UserId, Stock(2));
        var service = this.store.Service(TestQuotes.Stock(decimal.MaxValue));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketBuy(UserId, Stock(2)));
        await Assert.ThrowsAsync<TradingException>(() => service.MarketSell(UserId, Stock(1)));
        await Assert.ThrowsAsync<TradingException>(() => service.Liquidate(UserId));
        Assert.Null((await service.GetPortfolioAsync(UserId)).MarketValue);
        var saved = await this.store.LoadAsync();
        Assert.Equal(99_800m, saved.CashBalance);
        Assert.Equal(2m, Assert.Single(saved.Positions).Quantity);
    }

    [Fact]
    public async Task SameTickerAcrossAssetsUsesSeparateQuotesAndIgnoresCashInProfit()
    {
        var stock = 10m;
        var crypto = 20m;
        var service = this.store.Service(new TestQuotes((type, symbol) =>
        {
            Assert.Equal("ABC", symbol);
            return Task.FromResult<ISecurityPrice>(type == SecurityType.Stock
                ? new StockQuote { Symbol = "abc", LatestPrice = stock }
                : new CryptoPriceResult { Symbol = "ABC", Price = crypto });
        }));
        await service.MarketBuy(UserId, Stock(2, "abc"));
        await service.MarketBuy(UserId, Crypto(0.5m, " AbC "));
        stock = 12m;
        crypto = 8m;
        var refreshed = await service.GetPortfolioAsync(UserId);
        Assert.Equal(4m, refreshed.Positions.Single(p => p.SecurityType == SecurityType.Stock).UnrealizedPnl);
        Assert.Equal(-6m, refreshed.Positions.Single(p => p.SecurityType == SecurityType.Crypto).UnrealizedPnl);
        Assert.Equal(-2m, refreshed.UnrealizedPnL);
        Assert.Equal(99_998m, refreshed.MarketValue);
        await service.SetBalance(UserId, 1_000m);
        Assert.Equal(-2m, (await service.GetPortfolioAsync(UserId)).UnrealizedPnL);
        Assert.Equal(28m, await service.Liquidate(UserId));
        Assert.Equal(1_028m, (await this.store.LoadAsync()).CashBalance);
    }
}
