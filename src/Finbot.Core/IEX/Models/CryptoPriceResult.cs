namespace Finbot.Core.IEX.Models;
using Finbot.Data.Models;

public class CryptoPriceResult : ISecurityPrice
{
    public decimal? Price { get; set; }

    public SecurityType SecurityType => SecurityType.Crypto;

    public string Symbol { get; set; }
}
