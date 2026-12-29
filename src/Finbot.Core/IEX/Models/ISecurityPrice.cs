namespace Finbot.Core.IEX.Models;
using Finbot.Data.Models;

public interface ISecurityPrice
{
    SecurityType SecurityType { get; }

    string Symbol { get; }

    decimal? Price { get; }
}
