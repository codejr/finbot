# Finbot

> [!IMPORTANT]
> **[IEX Cloud has shut down](https://www.alphavantage.co/iexcloud_shutdown_analysis_and_migration/).** Finbot can no longer fetch stock or cryptocurrency prices from its original provider. For now, market quotes require a separate IEX-compatible API endpoint and key. We’re [evaluating alternative providers](https://github.com/codejr/finbot/issues/10) to restore this feature.
>
> In the meantime, set `marketdata__mode=sample` to [run Finbot with fixed prices](docs/development.md) without a market data key.

Finbot is a free, self-hosted **paper trading simulator for Discord**. Each participant starts with **$100,000 in virtual cash** and can practice buying and selling stocks and cryptocurrency. All trades are simulated. Finbot never connects to a brokerage or moves real money.

You can run the same exercise with friends, check the math by hand, then follow the calculation through the C# code and automated tests. The exercises use fixed sample prices and work without a market data account.

## Try a portfolio exercise

Follow the [setup guide](docs/development.md) to connect a test bot to a private Discord server with `marketdata__mode=sample`. Start with a fresh account. The prices below are fictional.

Type `/help` in Discord and select Finbot. Price quotes are public. Other slash replies are visible only to you. The [original `!` commands](docs/development.md#check-the-commands) still work and share the same account.

**What happens to your total portfolio value when you spend $400 on two different assets?** Predict the result before running `/portfolio`.

| Discord command | What to look for |
| --- | --- |
| `/price symbol:TSLA` | The sample price is $100 per share. |
| `/buy symbol:TSLA quantity:2` | Two shares cost $200. |
| `/buycrypto symbol:BTCUSD quantity:0.005` | At $40,000 per bitcoin, this fraction also costs $200. |
| `/portfolio` | You have $99,600 in cash and $400 in holdings. Total value is still $100,000 and unrealized profit is $0. |

The purchases moved $400 from cash into holdings. At these prices, your portfolio is still worth exactly what you started with.

**Now imagine the stock rises 10% and bitcoin falls 5%.** The sample prices stay fixed, so work this part out on paper.

<details>
<summary>Check your answer</summary>

The stock position gains $20 and the bitcoin position loses $10. Your cash stays at $99,600. The holdings are now worth $410, giving you a total of **$100,010** and an unrealized gain of **$10**.

</details>

## Explore the code

Finbot uses .NET, Discord.Net and SQLite. Start with the [sample prices](src/Finbot.Core/IEX/SampleFinDataClient.cs), follow a buy through the [portfolio service](src/Finbot.Core/Portfolios/PortfolioService.cs), then see how [portfolio totals](src/Finbot.Data/Models/Portfolio.cs) are calculated.

The [trading tests](src/Finbot.Tests/PortfolioServiceTests.cs) let you experiment with changing prices. In `BuysAtDifferentPricesUpdateOnePositionAtWeightedCost`, three shares cost $100 each and a fourth costs $140. Why is the average $110? Try changing the fourth price and predict how it affects cash, average cost and unrealized profit.

## Run the tests locally

From the repository root, pick either Docker Compose or the .NET 11 SDK. Both paths run the test suite without Discord or market data credentials. The first build downloads dependencies.

**Docker Compose**

```sh
docker compose run --rm --build tests
docker compose run --rm --build finbot --migrate
```

**.NET 11**

```sh
dotnet test src/Finbot.sln
dotnet run --project src/Finbot.Service -- --migrate --database:name finbot.db
```

The second command initializes SQLite and exits. Repeat it to check that the database reports zero pending migrations. Tests use isolated in-memory databases and temporary SQLite files.

## Market data

Sample mode makes no external price requests. [Alpha Vantage](https://www.alphavantage.co/) is one candidate for exercises using end-of-day prices. Its API key won’t work with Finbot’s current IEX client.

Discord replies can show prices, simulated trade confirmations and portfolio values to multiple people. Before using an external feed, confirm that the provider permits shared display, simulated trades and storage of execution prices. Keep API keys private.

## Further reading

- [Discord setup and command examples](docs/development.md)
- [Trading rules, calculations and database upgrades](docs/trading.md)
- [Deploy a single Discord worker on Fly.io](docs/fly.md) and [configure automatic deployments from GitHub](docs/fly.md#automatic-deployments-from-github)
- [Hosting, backups and recovery](docs/hosting.md)
- [Project roadmap](https://github.com/codejr/finbot/issues/42)

## License

Finbot is licensed under the [MIT License](LICENSE).
