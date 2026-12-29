namespace Finbot.Data.Models;

public enum SecurityType
{
    Stock,
    Crypto
}

public class Position
{
    public int PositionId { get; set; }

    public string Symbol { get; set; }

    public decimal Quantity { get; set; }

    public decimal AveragePrice { get; set; }

    public decimal? LatestPrice { get; set; }

    public SecurityType SecurityType { get; set; }

    public int PortfolioId { get; set; }

    public Portfolio Portfolio { get; set; }

    public decimal? UnrealizedPnl => this.LatestPrice is > 0 ? this.Quantity * (this.LatestPrice - this.AveragePrice) : null;

    public decimal? MarketValue => this.LatestPrice is > 0 ? this.LatestPrice * this.Quantity : null;

    public string Valuation => this.LatestPrice is > 0
        ? $"Market Value: {this.MarketValue:C} - Unrealized PnL: {this.UnrealizedPnl:C}"
        : "Price unavailable";
}
