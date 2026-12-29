namespace Finbot.Core.IEX.Models;
using Finbot.Data.Models;

public class StockQuote : ISecurityPrice
{
    public SecurityType SecurityType => SecurityType.Stock;

    public string Symbol { get; set; }

    public decimal? LatestPrice { get; set; }

    public decimal? Price => this.LatestPrice;
}
