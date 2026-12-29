namespace Finbot.Tests;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Finbot.Core.IEX.Models;
using Finbot.Core.Models;
using Finbot.Core.Portfolios;
using Finbot.Data;
using Finbot.Data.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Xunit;

public sealed class ConcurrentTradingTests
{
    private static Trade Shares(int quantity) => new() { Symbol = "TSLA", SecurityType = SecurityType.Stock, Quantity = quantity };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompetingOrdersCannotSpendTheSameCashOrSellTheSameShares(bool selling)
    {
        using var store = new TradingDatabase(useFile: true);
        if (selling)
        {
            await store.Service().MarketBuy(1, Shares(1000));
        }

        // Both operations must reach the provider before either receives a price.
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        var quotes = new TestQuotes(async (_, symbol) =>
        {
            if (Interlocked.Increment(ref requests) == 2)
            {
                gate.TrySetResult();
            }

            await gate.Task.WaitAsync(TimeSpan.FromSeconds(10));
            return new StockQuote { Symbol = symbol, LatestPrice = 100m };
        });

        async Task<bool> Submit()
        {
            var service = store.Service(quotes);
            try
            {
                if (selling)
                {
                    await service.MarketSell(1, Shares(600));
                }
                else
                {
                    await service.MarketBuy(1, Shares(600));
                }

                return true;
            }
            catch (TradingException)
            {
                return false;
            }
        }

        var results = await Task.WhenAll(Submit(), Submit());
        Assert.Single(results, success => success);
        var account = await store.LoadAsync();
        Assert.Equal(selling ? 60_000m : 40_000m, account.CashBalance);
        Assert.Equal(selling ? 400m : 600m, Assert.Single(account.Positions).Quantity);
    }

    [Fact]
    public async Task ConcurrentFirstVisitsAndBuysKeepOneAccountAndEveryFill()
    {
        using var store = new TradingDatabase(useFile: true);
        var service = store.Service();
        await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Task.Run(async () =>
        {
            await service.GetPortfolioAsync(1);
            await service.MarketBuy(1, Shares(1));
        })));

        var account = await store.LoadAsync();
        Assert.Equal(99_400m, account.CashBalance);
        Assert.Equal(6m, Assert.Single(account.Positions).Quantity);
    }

    [Fact]
    public async Task LiquidationRejectsHoldingsChangedDuringPriceLookup()
    {
        using var store = new TradingDatabase(useFile: true);
        await store.Service().MarketBuy(1, Shares(1));
        var duringLookup = new TestQuotes(async (_, symbol) =>
        {
            await store.Service().MarketBuy(1, Shares(2));
            return new StockQuote { Symbol = symbol, LatestPrice = 150m };
        });

        var error = await Assert.ThrowsAsync<TradingException>(() => store.Service(duringLookup).Liquidate(1));
        Assert.Contains("holdings changed", error.Message);
        var account = await store.LoadAsync();
        Assert.Equal(99_700m, account.CashBalance);
        Assert.Equal(3m, Assert.Single(account.Positions).Quantity);
    }

    [Fact]
    public async Task BuyRechecksAvailableCashAfterOwnerAdjustment()
    {
        using var store = new TradingDatabase(useFile: true);
        await store.Service().GetPortfolioAsync(1);
        var duringLookup = new TestQuotes(async (_, symbol) =>
        {
            await store.Service().SetBalance(1, 25m);
            return new StockQuote { Symbol = symbol, LatestPrice = 100m };
        });
        await Assert.ThrowsAsync<TradingException>(() => store.Service(duringLookup).MarketBuy(1, Shares(1)));
        var account = await store.LoadAsync();
        Assert.Equal(25m, account.CashBalance);
        Assert.Empty(account.Positions);
    }

    [Theory]
    [InlineData("buy")]
    [InlineData("sell")]
    [InlineData("liquidate")]
    [InlineData("balance")]
    public async Task FailureAfterSaveRollsBackAllWrites(string operation)
    {
        using var store = new TradingDatabase(useFile: true);
        await store.Service().MarketBuy(1, Shares(3));
        var service = new PortfolioService(TestQuotes.Stock(150m), new FailingFactory(store));

        await Assert.ThrowsAsync<InjectedFailure>(() => operation switch
        {
            "buy" => service.MarketBuy(1, Shares(1)),
            "sell" => service.MarketSell(1, Shares(2)),
            "liquidate" => service.Liquidate(1),
            "balance" => service.SetBalance(1, 10m),
            _ => throw new InvalidOperationException()
        });

        var account = await store.LoadAsync();
        Assert.Equal(99_700m, account.CashBalance);
        var position = Assert.Single(account.Positions);
        Assert.Equal(3m, position.Quantity);
        Assert.Equal(100m, position.AveragePrice);
        Assert.Equal(100m, position.LatestPrice);
    }

    private sealed class InjectedFailure : Exception;

    private sealed class FailingFactory(TradingDatabase store) : IDbContextFactory<FinbotDataContext>
    {
        public FinbotDataContext CreateDbContext()
        {
            using var original = store.CreateDbContext();
            var options = new DbContextOptionsBuilder<FinbotDataContext>()
                .UseSqlite(original.Database.GetConnectionString())
                .AddInterceptors(new FailAfterSave())
                .Options;
            return new FinbotDataContext(options);
        }
    }

    private sealed class FailAfterSave : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
            => throw new InjectedFailure();
    }
}
