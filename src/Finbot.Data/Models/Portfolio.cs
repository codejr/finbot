namespace Finbot.Data.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

public class Portfolio
{
    public int PortfolioId { get; set; }

    public string DiscordUserId { get; set; }

    public decimal CashBalance { get; set; }

    public List<Position> Positions { get; } = new List<Position>();

    public decimal? MarketValue => this.Total(this.CashBalance, p => p.MarketValue);

    public decimal? UnrealizedPnL => this.Total(0m, p => p.UnrealizedPnl);

    private decimal? Total(decimal? total, Func<Position, decimal?> value)
    {
        // Unlike Enumerable.Sum, nullable addition propagates an unavailable price.
        try
        {
            foreach (var position in this.Positions)
            {
                total += value(position);
            }

            return total;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (var position in this.Positions)
        {
            sb.AppendLine(CultureInfo.CurrentCulture, $"{position.Symbol} - {position.SecurityType} - {position.Valuation}");
        }

        sb.AppendLine(CultureInfo.CurrentCulture, $"Cash: {this.CashBalance:C}");
        sb.Append(CultureInfo.CurrentCulture, $"**Total Market Value: {this.MarketValue?.ToString("C", CultureInfo.CurrentCulture) ?? "Unavailable"}**");
        return sb.ToString();
    }
}
