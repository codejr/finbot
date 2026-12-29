# Finbot

Finbot is a Discord game for simulating stock and cryptocurrency trades with friends. Each player starts with $100,000 in virtual cash.

## Try it locally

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

## Run a test bot

Follow the [local development guide](docs/development.md) to create a Discord test bot, set a token, and try commands with fixed sample prices. The original IEX Cloud service has shut down. Sample mode needs no market data account.

Read the [trading rules and upgrade guide](docs/trading.md) and [hosting and SQLite recovery](docs/hosting.md) before running a persistent game. The [roadmap](https://github.com/codejr/finbot/issues/42) tracks the live data replacement and Discord improvements.

![Example Finbot portfolio in Discord](https://user-images.githubusercontent.com/563748/142296666-1f828ddd-dac9-4ba9-890b-514844d477b0.png)
