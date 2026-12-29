namespace Finbot.Tests;
using System;
using System.Threading.Tasks;
using Finbot.Core.IEX;
using Finbot.Core.IEX.Models;
using Finbot.Core.Models;
using Finbot.Core.Portfolios;
using Finbot.Data;
using Finbot.Data.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

public sealed class PortfolioServiceTests : IDisposable
{
    private const ulong UserId = 42;
    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private readonly SampleFinDataClient quotes = new();

    public PortfolioServiceTests()
    {
        // Keep the SQLite database alive across independent command and assertion contexts.
        this.connection.Open();
        using var db = new FinbotDataContext(this.connection);
        db.Database.Migrate();
    }

    public void Dispose() => this.connection.Dispose();

    [Fact]
    public async Task FirstVisitCreatesOnePortfolioAndLaterVisitsKeepItsBalance()
    {
        using (var db = new FinbotDataContext(this.connection))
        {
            var service = new PortfolioService(this.quotes, db);
            var portfolio = await service.GetPortfolioAsync(UserId);
            Assert.Equal("42", portfolio.DiscordUserId);
            Assert.Equal(100_000m, portfolio.CashBalance);
            await service.SetBalance(UserId, 500m);
        }

        using var reopened = new FinbotDataContext(this.connection);
        var existing = await new PortfolioService(this.quotes, reopened).GetPortfolioAsync(UserId);
        Assert.Equal(500m, existing.CashBalance);
        Assert.Equal(1, await reopened.Portfolios.CountAsync());
    }

    [Fact]
    public async Task BuysAtDifferentPricesUpdateOnePositionAtWeightedCost()
    {
        var trade = new Trade { Symbol = "TSLA", Quantity = 3, SecurityType = SecurityType.Stock };
        using (var db = new FinbotDataContext(this.connection))
        {
            var fill = await new PortfolioService(this.quotes, db).MarketBuy(UserId, trade);
            Assert.Equal("TSLA", fill.Symbol);
            Assert.Equal(100m, fill.Price);
        }

        var first = await this.LoadPortfolioAsync();
        Assert.Equal(99_700m, first.CashBalance);
        Assert.Equal(3m, Assert.Single(first.Positions).Quantity);

        using (var db = new FinbotDataContext(this.connection))
        {
            trade.Quantity = 1;
            var fill = await new PortfolioService(new StockQuotes(140m), db).MarketBuy(UserId, trade);
            Assert.Equal(140m, fill.Price);
        }

        var updated = await this.LoadPortfolioAsync();
        Assert.Equal(99_560m, updated.CashBalance);
        var position = Assert.Single(updated.Positions);
        Assert.Equal(4m, position.Quantity);
        Assert.Equal(110m, position.AveragePrice);
        Assert.Equal(120m, position.UnrealizedPnl);
    }

    [Fact]
    public async Task PartialSaleKeepsCostBasisAndOmittedQuantitySellsRemainder()
    {
        var trade = new Trade { Symbol = "TSLA", Quantity = 3, SecurityType = SecurityType.Stock };
        using (var db = new FinbotDataContext(this.connection))
        {
            var service = new PortfolioService(this.quotes, db);
            await service.MarketBuy(UserId, trade);
            trade.Quantity = 1;
            var fill = await service.MarketSell(UserId, trade);
            Assert.Equal(100m, fill.Price);
        }

        var partial = await this.LoadPortfolioAsync();
        Assert.Equal(99_800m, partial.CashBalance);
        var remaining = Assert.Single(partial.Positions);
        Assert.Equal(2m, remaining.Quantity);
        Assert.Equal(100m, remaining.AveragePrice);

        using (var db = new FinbotDataContext(this.connection))
        {
            trade.Quantity = null;
            await new PortfolioService(new StockQuotes(125m), db).MarketSell(UserId, trade);
        }

        var closed = await this.LoadPortfolioAsync();
        Assert.Empty(closed.Positions);
        Assert.Equal(100_050m, closed.CashBalance);
    }

    [Fact]
    public async Task LiquidationClosesStockAndFractionalCryptoHoldings()
    {
        using (var db = new FinbotDataContext(this.connection))
        {
            var service = new PortfolioService(this.quotes, db);
            await service.MarketBuy(UserId, new Trade { Symbol = "AAPL", Quantity = 2, SecurityType = SecurityType.Stock });
            var fill = await service.MarketBuy(UserId, new Trade { Symbol = "BTCUSD", Quantity = 0.125m, SecurityType = SecurityType.Crypto });
            Assert.Equal(40_000m, fill.Price);
        }

        var open = await this.LoadPortfolioAsync();
        Assert.Equal(94_700m, open.CashBalance);
        Assert.Equal(0.125m, Assert.Single(open.Positions, p => p.SecurityType == SecurityType.Crypto).Quantity);

        using (var db = new FinbotDataContext(this.connection))
        {
            var proceeds = await new PortfolioService(this.quotes, db).Liquidate(UserId);
            Assert.Equal(5_300m, proceeds);
        }

        var closed = await this.LoadPortfolioAsync();
        Assert.Empty(closed.Positions);
        Assert.Equal(100_000m, closed.CashBalance);
    }

    [Fact]
    public async Task UnknownSampleSymbolDoesNotChangeExistingPortfolio()
    {
        using var db = new FinbotDataContext(this.connection);
        var service = new PortfolioService(this.quotes, db);
        await service.GetPortfolioAsync(UserId);
        var trade = new Trade { Symbol = "UNKNOWN", Quantity = 1, SecurityType = SecurityType.Stock };
        await Assert.ThrowsAsync<ArgumentException>(() => service.MarketBuy(UserId, trade));

        var unchanged = await this.LoadPortfolioAsync();
        Assert.Empty(unchanged.Positions);
        Assert.Equal(100_000m, unchanged.CashBalance);
    }

    private async Task<Portfolio> LoadPortfolioAsync()
    {
        using var db = new FinbotDataContext(this.connection);
        return await db.Portfolios.Include(p => p.Positions).SingleAsync();
    }

    private sealed class StockQuotes(decimal price) : IFinDataClient
    {
        public Task<ISecurityPrice> GetPriceAsync(string symbol) =>
            Task.FromResult<ISecurityPrice>(new StockQuote { Symbol = symbol, LatestPrice = price });

        public Task<ISecurityPrice> GetCryptoPriceAsync(string symbol) => throw new NotSupportedException();
    }
}
