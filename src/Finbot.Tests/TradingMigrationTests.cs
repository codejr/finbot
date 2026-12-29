namespace Finbot.Tests;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Finbot.Data.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

public sealed class TradingMigrationTests
{
    private const string PreviousMigration = "20210221071406_Pid";

    [Fact]
    public async Task UpgradingAnExistingFileNormalizesSymbolsAndPreservesBothAssetTypes()
    {
        using var store = new TradingDatabase(useFile: true, migrate: false);
        await SeedPreviousSchemaAsync(store);
        await using (var db = store.CreateDbContext())
        {
            await db.Database.MigrateAsync();
        }

        var account = await store.LoadAsync();
        Assert.Equal(1, account.PortfolioId);
        Assert.Equal("42", account.DiscordUserId);
        Assert.Equal(99_500m, account.CashBalance);
        Assert.Equal(2, account.Positions.Count);
        Assert.All(account.Positions, p => Assert.Equal("ABC", p.Symbol));
        var share = account.Positions.Single(p => p.SecurityType == SecurityType.Stock);
        Assert.Equal(1, share.PositionId);
        Assert.Equal(2m, share.Quantity);
        Assert.Equal(100m, share.AveragePrice);
        Assert.Equal(120m, share.LatestPrice);
        Assert.Equal(0.25m, account.Positions.Single(p => p.SecurityType == SecurityType.Crypto).Quantity);

        await using var reopened = store.CreateDbContext();
        Assert.Empty(await reopened.Database.GetPendingMigrationsAsync());
        Assert.False(reopened.Database.HasPendingModelChanges());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DuplicateKeysStopTheUpgradeAndAllowARepairedFileToBeRetried(bool duplicateAccount)
    {
        using var store = new TradingDatabase(useFile: true, migrate: false);
        await SeedPreviousSchemaAsync(store);
        await using (var db = store.CreateDbContext())
        {
            if (duplicateAccount)
            {
                await db.Database.ExecuteSqlRawAsync("""
                    INSERT INTO Portfolios (PortfolioId, DiscordUserId, CashBalance) VALUES (2, '42 ', '650.00')
                    """);
            }
            else
            {
                await db.Database.ExecuteSqlRawAsync("""
                    INSERT INTO Positions (PositionId, PortfolioId, SecurityType, Symbol, Quantity, AveragePrice, LatestPrice)
                    VALUES (3, 1, 0, 'ABC', '5', '120', '105')
                    """);
            }

            var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.MigrateAsync());
            Assert.Contains("docs/trading.md", error.Message);
        }

        // Simulate an operator correcting the conflicting identifier from known records.
        await using (var db = store.CreateDbContext())
        {
            Assert.Equal(PreviousMigration, (await db.Database.GetAppliedMigrationsAsync()).Last());
            Assert.Equal(" abc ", (await db.Positions.SingleAsync(p => p.PositionId == 1)).Symbol);
            if (duplicateAccount)
            {
                Assert.Equal(650m, (await db.Portfolios.SingleAsync(p => p.PortfolioId == 2)).CashBalance);
                await db.Database.ExecuteSqlRawAsync("UPDATE Portfolios SET DiscordUserId = '43' WHERE PortfolioId = 2");
            }
            else
            {
                Assert.Equal(5m, (await db.Positions.SingleAsync(p => p.PositionId == 3)).Quantity);
                await db.Database.ExecuteSqlRawAsync("UPDATE Positions SET Symbol = 'XYZ' WHERE PositionId = 3");
            }
        }

        await using var repaired = store.CreateDbContext();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await repaired.Database.MigrateAsync(timeout.Token);
        Assert.Equal(duplicateAccount ? 2 : 1, await repaired.Portfolios.CountAsync());
        Assert.Equal(duplicateAccount ? 2 : 3, await repaired.Positions.CountAsync());
    }

    [Fact]
    public async Task InvalidLegacyIdentifiersStopBeforeChangingAnyHoldings()
    {
        using var store = new TradingDatabase(useFile: true, migrate: false);
        await SeedPreviousSchemaAsync(store);
        await using var db = store.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("UPDATE Positions SET Symbol = NULL WHERE PositionId = 2");
        var error = await Assert.ThrowsAsync<SqliteException>(() => db.Database.MigrateAsync());
        Assert.Contains("docs/trading.md", error.Message);
        Assert.Equal(PreviousMigration, (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.Equal(" abc ", (await db.Positions.SingleAsync(p => p.PositionId == 1)).Symbol);
        Assert.Equal(2, await db.Positions.CountAsync());
    }

    [Fact]
    public async Task DatabaseEnforcesUniqueAccountsAndCanonicalHoldingsForDirectWrites()
    {
        using var store = new TradingDatabase();
        await using var db = store.CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("INSERT INTO Portfolios (DiscordUserId, CashBalance) VALUES ('42', '10')");
        await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO Portfolios (DiscordUserId, CashBalance) VALUES ('42', '20')"));
        await Assert.ThrowsAsync<SqliteException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO Portfolios (DiscordUserId, CashBalance) VALUES ('042', '20')"));

        Task AddPosition(string ticker) => db.Database.ExecuteSqlAsync($"""
            INSERT INTO Positions (PortfolioId, SecurityType, Symbol, Quantity, AveragePrice)
            VALUES (1, 0, {ticker}, '1', '100')
            """);
        await AddPosition("ABC");
        await Assert.ThrowsAsync<SqliteException>(() => AddPosition("ABC"));
        await Assert.ThrowsAsync<SqliteException>(() => AddPosition("abc"));
        await Assert.ThrowsAsync<SqliteException>(() => AddPosition(" ABC "));
        Assert.Single(await db.Positions.ToListAsync());
    }

    private static async Task SeedPreviousSchemaAsync(TradingDatabase store)
    {
        await using var db = store.CreateDbContext();
        await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO Portfolios (PortfolioId, DiscordUserId, CashBalance) VALUES (1, '42', '99500.00');
            INSERT INTO Positions (PositionId, PortfolioId, SecurityType, Symbol, Quantity, AveragePrice, LatestPrice)
            VALUES (1, 1, 0, ' abc ', '2', '100', '120'), (2, 1, 1, 'ABC', '0.25', '1200', '1300');
            """);
    }
}
