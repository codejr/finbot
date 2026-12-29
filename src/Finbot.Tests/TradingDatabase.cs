namespace Finbot.Tests;
using System;
using System.IO;
using System.Threading.Tasks;
using Finbot.Core.IEX;
using Finbot.Core.IEX.Models;
using Finbot.Core.Portfolios;
using Finbot.Data;
using Finbot.Data.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

internal sealed class TradingDatabase : IDbContextFactory<FinbotDataContext>, IDisposable
{
    private readonly SqliteConnection connection;
    private readonly DirectoryInfo directory;
    private readonly DbContextOptions<FinbotDataContext> options;

    public TradingDatabase(bool useFile = false, bool migrate = true)
    {
        var builder = new DbContextOptionsBuilder<FinbotDataContext>();
        if (useFile)
        {
            this.directory = Directory.CreateTempSubdirectory("finbot-tests-");
            builder.UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(this.directory.FullName, "test.db"),
                Pooling = false,
                DefaultTimeout = 5
            }.ToString());
        }
        else
        {
            this.connection = new SqliteConnection("Data Source=:memory:");
            this.connection.Open();
            builder.UseSqlite(this.connection);
        }

        this.options = builder.Options;
        if (migrate)
        {
            using var db = this.CreateDbContext();
            db.Database.Migrate();
        }
    }

    public FinbotDataContext CreateDbContext() => new(this.options);

    public PortfolioService Service(IFinDataClient quotes = null) => new(quotes ?? new SampleFinDataClient(), this);

    public async Task<Portfolio> LoadAsync()
    {
        await using var db = this.CreateDbContext();
        return await db.Portfolios.Include(p => p.Positions).SingleAsync();
    }

    public void Dispose()
    {
        this.connection?.Dispose();
        this.directory?.Delete(recursive: true);
    }
}

internal sealed class TestQuotes(Func<SecurityType, string, Task<ISecurityPrice>> get) : IFinDataClient
{
    public Task<ISecurityPrice> GetPriceAsync(string symbol) => get(SecurityType.Stock, symbol);

    public Task<ISecurityPrice> GetCryptoPriceAsync(string symbol) => get(SecurityType.Crypto, symbol);

    public static TestQuotes Returning(ISecurityPrice quote) => new((_, _) => Task.FromResult(quote));

    public static TestQuotes Stock(decimal price) => Returning(new StockQuote { Symbol = "TSLA", LatestPrice = price });
}
