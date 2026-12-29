namespace Finbot.Core.IEX;
using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Finbot.Core.IEX.Models;
using Finbot.Core.Models;
using Finbot.Core.Portfolios;
using Finbot.Data.Models;

public static class QuoteExtensions
{
    public static async Task<Quote> GetQuoteAsync(this IFinDataClient client, Instrument instrument)
    {
        ISecurityPrice response;
        try
        {
            response = instrument.Type == SecurityType.Stock
                ? await client.GetPriceAsync(instrument.Symbol)
                : await client.GetCryptoPriceAsync(instrument.Symbol);
        }
        catch (Exception ex) when (ex is ArgumentException or HttpRequestException or TimeoutException
            or OperationCanceledException or JsonException or FormatException or OverflowException)
        {
            throw Unavailable(instrument);
        }

        if (response?.Price is not decimal price || price <= 0 || response.SecurityType != instrument.Type ||
            !string.Equals(response.Symbol?.Trim(), instrument.Symbol, StringComparison.OrdinalIgnoreCase))
        {
            throw Unavailable(instrument);
        }

        return new Quote(instrument, price);
    }

    private static TradingException Unavailable(Instrument instrument) =>
        new($"No valid {instrument.Type} price for {instrument.Symbol}. Your account is unchanged.");
}
