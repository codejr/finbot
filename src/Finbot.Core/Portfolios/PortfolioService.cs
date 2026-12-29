namespace Finbot.Core.Portfolios;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Finbot.Core.IEX;
using Finbot.Core.Models;
using Finbot.Data;
using Finbot.Data.Models;
using Microsoft.EntityFrameworkCore;

public sealed class PortfolioService(IFinDataClient client, IDbContextFactory<FinbotDataContext> factory) : IPortfolioService
{
    private const decimal DefaultBalance = 100_000m;

    public async Task<Portfolio> GetPortfolioAsync(ulong userId)
    {
        var portfolio = await this.ReadAsync(userId)
            ?? await this.UpdateAsync(userId, p => p);

        // Value the detached snapshot only. A failed refresh must not reuse the last fill.
        await Task.WhenAll(portfolio.Positions.Select(async position =>
        {
            try
            {
                var quote = await client.GetQuoteAsync(Instrument.From(position));
                // A valid unit price can still overflow or round to zero for this holding.
                quote.ValueFor(position.Quantity);
                position.LatestPrice = quote.Price;
            }
            catch (TradingException)
            {
                position.LatestPrice = null;
            }
        }));

        return portfolio;
    }

    public async Task<Quote> MarketBuy(ulong userId, Trade trade)
    {
        var instrument = new Instrument(trade.SecurityType, trade.Symbol);
        var quantity = trade.Quantity ?? throw new TradingException("Specify a quantity to buy.");
        ValidateQuantity(instrument, quantity);
        var quote = await client.GetQuoteAsync(instrument);
        var cost = quote.ValueFor(quantity);

        return await this.UpdateAsync(userId, portfolio =>
        {
            if (cost > portfolio.CashBalance)
            {
                throw new TradingException("Insufficient cash for this purchase.");
            }

            var position = portfolio.Positions.SingleOrDefault(p => Instrument.From(p) == instrument);
            if (position == null)
            {
                position = new Position { Symbol = instrument.Symbol, SecurityType = instrument.Type };
                portfolio.Positions.Add(position);
            }

            var newQuantity = AddExact(position.Quantity, quantity);
            position.AveragePrice = position.Quantity == 0
                ? quote.Price
                : (position.Quantity * position.AveragePrice + cost) / newQuantity;
            position.Quantity = newQuantity;
            position.LatestPrice = quote.Price;
            portfolio.CashBalance = AddExact(portfolio.CashBalance, -cost);
            return quote;
        });
    }

    public async Task<Quote> MarketSell(ulong userId, Trade trade)
    {
        var instrument = new Instrument(trade.SecurityType, trade.Symbol);
        var requested = trade.Quantity;
        if (requested.HasValue)
        {
            ValidateQuantity(instrument, requested.Value);
        }

        var quote = await client.GetQuoteAsync(instrument);
        return await this.UpdateAsync(userId, portfolio =>
        {
            var position = portfolio.Positions.SingleOrDefault(p => Instrument.From(p) == instrument)
                ?? throw new TradingException("You do not hold this security.");
            var quantity = requested ?? position.Quantity;
            if (quantity > position.Quantity)
            {
                throw new TradingException("You cannot sell more than you hold.");
            }

            portfolio.CashBalance = AddExact(portfolio.CashBalance, quote.ValueFor(quantity));
            if (quantity == position.Quantity)
            {
                portfolio.Positions.Remove(position);
            }
            else
            {
                position.Quantity = AddExact(position.Quantity, -quantity);
                position.LatestPrice = quote.Price;
            }

            return quote;
        });
    }

    public async Task<decimal> Liquidate(ulong userId)
    {
        var snapshot = await this.ReadAsync(userId);
        if (snapshot == null || snapshot.Positions.Count == 0)
        {
            throw new TradingException("You have no open positions.");
        }

        var quotes = await Task.WhenAll(snapshot.Positions.Select(p => client.GetQuoteAsync(Instrument.From(p))));
        var prices = quotes.ToDictionary(q => q.Instrument);
        return await this.UpdateAsync(userId, portfolio =>
        {
            // Do not sell holdings acquired or resized while prices were in flight.
            if (!Holdings(snapshot).SequenceEqual(Holdings(portfolio)))
            {
                throw new TradingException("Your holdings changed while pricing them. Retry liquidation.");
            }

            var proceeds = 0m;
            foreach (var position in portfolio.Positions)
            {
                proceeds = AddExact(proceeds, prices[Instrument.From(position)].ValueFor(position.Quantity));
            }

            portfolio.CashBalance = AddExact(portfolio.CashBalance, proceeds);
            portfolio.Positions.Clear();
            return proceeds;
        });

        static IEnumerable<(int, Instrument, decimal)> Holdings(Portfolio p) =>
            p.Positions.OrderBy(x => x.PositionId).Select(x => (x.PositionId, Instrument.From(x), x.Quantity));
    }

    public Task SetBalance(ulong userId, decimal newBalance)
    {
        if (newBalance < 0)
        {
            throw new TradingException("Cash cannot be negative.");
        }

        return this.UpdateAsync(userId, p => p.CashBalance = newBalance);
    }

    private async Task<Portfolio> ReadAsync(ulong userId)
    {
        await using var db = await factory.CreateDbContextAsync();
        var id = userId.ToString(CultureInfo.InvariantCulture);
        return await db.Portfolios.AsNoTracking().Include(p => p.Positions).SingleOrDefaultAsync(p => p.DiscordUserId == id);
    }

    private async Task<T> UpdateAsync<T>(ulong userId, Func<Portfolio, T> update)
    {
        await using var db = await factory.CreateDbContextAsync();
        // Microsoft.Data.Sqlite takes the write lock at BEGIN IMMEDIATE, before this read.
        // Keep all provider I/O outside the transaction. Disposal rolls back failed writes.
        await using var transaction = await db.Database.BeginTransactionAsync();
        var id = userId.ToString(CultureInfo.InvariantCulture);
        var portfolio = await db.Portfolios.Include(p => p.Positions).SingleOrDefaultAsync(p => p.DiscordUserId == id);
        if (portfolio == null)
        {
            portfolio = new Portfolio { DiscordUserId = id, CashBalance = DefaultBalance };
            db.Portfolios.Add(portfolio);
        }

        T result;
        try
        {
            result = update(portfolio);
        }
        catch (OverflowException)
        {
            throw new TradingException("This trade exceeds the supported range. Your account is unchanged.");
        }

        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return result;
    }

    private static void ValidateQuantity(Instrument instrument, decimal quantity)
    {
        if (quantity <= 0 || (instrument.Type == SecurityType.Stock && quantity != decimal.Truncate(quantity)))
        {
            throw new TradingException("Use a positive quantity and whole shares for stocks.");
        }
    }

    private static decimal AddExact(decimal value, decimal delta)
    {
        // Decimal can silently round away a small debit or credit when the balance is large.
        var result = value + delta;
        if (result - value != delta || result - delta != value)
        {
            throw new TradingException("Amount exceeds the supported precision.");
        }

        return result;
    }
}
