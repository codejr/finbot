namespace Finbot.Core.Models;
using System;
using System.Linq;
using Finbot.Core.Portfolios;
using Finbot.Data.Models;

public sealed record Instrument
{
    public Instrument(SecurityType type, string symbol)
    {
        var ticker = symbol?.Trim();
        if (!Enum.IsDefined(type) || string.IsNullOrEmpty(ticker) || ticker.Any(c => c is < '!' or > '~'))
        {
            throw new TradingException("Use a valid security type and a ticker without spaces.");
        }

        this.Type = type;
        this.Symbol = ticker.ToUpperInvariant();
    }

    public SecurityType Type { get; }

    public string Symbol { get; }

    public static Instrument From(Position position) => new(position.SecurityType, position.Symbol);
}

public sealed record Quote(Instrument Instrument, decimal Price)
{
    public string Symbol => this.Instrument.Symbol;

    public decimal ValueFor(decimal quantity)
    {
        try
        {
            var value = quantity * this.Price;
            return value > 0 ? value : throw new TradingException($"The value of {this.Symbol} is too small.");
        }
        catch (OverflowException)
        {
            throw new TradingException($"The value of {this.Symbol} exceeds the supported range.");
        }
    }
}
