# Developing Finbot

Run commands from the repository root. Use a dedicated test bot, server and database. A Discord login is optional for building, testing and checking migrations.

## Test without credentials

### Docker

Install Docker with the Compose v2 command (`docker compose`). You can skip installing .NET locally.

```sh
docker compose run --rm --build tests
docker compose run --rm --build finbot --migrate
docker compose run --rm finbot --migrate
```

The test container has no external network or data volume. The build downloads packages. Each migration command starts a fresh runtime container and uses the same named volume. Expect the first run on a new volume to apply migrations and the second to apply zero. Use `--build` again after source changes.

### .NET SDK

Install the [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0). Use this path for breakpoints and quick edits.

```sh
dotnet restore src/Finbot.sln
dotnet build src/Finbot.sln --no-restore
dotnet test src/Finbot.sln --no-build
dotnet run --project src/Finbot.Service -- --migrate --database:name finbot.db
```

For a focused test during development, run `dotnet test src/Finbot.Tests --filter FullyQualifiedName~PartialSale`. Each test starts with a fresh SQLite database and applies the real migrations.

The migration command **updates the specified file**. The relative path `finbot.db` resolves in the worker's current directory. Use an absolute path if switching between the CLI and an IDE. Create the parent directory first.

## Connect a development server

1. Create an application in the [Discord Developer Portal](https://discord.com/developers/applications). Use its **Bot** page to generate a token. Keep it private. If it leaks, reset it there.
2. On the **Bot** page, enable **Message Content Intent** under **Privileged Gateway Intents**. The current commands read messages starting with `!`. Member and presence intents are unnecessary.
3. Under **Installation**, configure **Guild Install** with the `bot` scope and **View Channels**, **Send Messages** and **Embed Links** permissions. Use the install link to add the bot to a server you manage. Check channel permission overrides.
4. Choose **one** of the run methods below. Running two processes with the same token can cause duplicate trades.

The worker receives events over the Discord Gateway. It needs outbound connectivity. Leave the interactions endpoint blank. There are no slash commands to register.

### Run with Compose

```sh
cp -n .env.example .env
```

Set `discord__token` in `.env` to the raw bot token. Keep `marketdata__mode=sample`. Then run the following command.

```sh
docker compose up --build finbot
```

Use Ctrl+C to stop. The database survives `docker compose down`. Avoid `down -v` unless you intend to delete the volume.

### Run with the SDK

The checked-in launch profile selects Development. Store the bot token using .NET user secrets. Replace the placeholder locally and avoid recording real tokens in shared terminal history.

```sh
dotnet user-secrets set "discord:token" "<your-test-bot-token>" --project src/Finbot.Service
dotnet user-secrets set "marketdata:mode" "sample" --project src/Finbot.Service
dotnet user-secrets set "database:name" "finbot.db" --project src/Finbot.Service
dotnet run --project src/Finbot.Service
```

The SDK does not load Compose's `.env`. Environment variables override user secrets. The SDK file and Docker volume are separate.

## Check the commands

Wait for the connected message in the logs. In an ordinary test channel, send `!help` without mentioning the bot. On a fresh account, use the following sequence.

| Message | Expected result with sample prices |
| --- | --- |
| `!price TSLA` | A $100 unit price |
| `!buy TSLA 2` | Two shares for $200 |
| `!buycrypto BTCUSD 0.125` | A fractional holding for $5,000 |
| `!portfolio` | $94,800 cash, $100,000 total value and $0 unrealized profit |
| `!sell TSLA 1` | One share left |
| `!sellcrypto BTCUSD` | All Bitcoin sold |
| `!liquidate` | Remaining share sold, cash back to $100,000 |

Restart the worker before the sale and check `!portfolio` again to verify persistence. Try `!sell TSLA 0` and `!buy UNKNOWN 1` to check that each rejection leaves the account unchanged. See the [trading rules](trading.md) for pricing, precision and liquidation. Also try `!help` in a DM if the server allows DMs. Currency formatting depends on the host locale.

Use `!pricecrypto ETHUSD` for a crypto quote and `!portfolio @player` to view another player. Omit the quantity to sell an entire position. Only the bot owner can run `!setbalance @player 50000` or `!liquidate @player`. A player's account currently follows their Discord user ID across servers.

## Configuration and troubleshooting

| Environment variable | Meaning |
| --- | --- |
| `database__name` | SQLite file path, required. Compose defaults to `/data/finbot.db`. |
| `discord__token` | Raw Discord bot token, required for a connected worker. |
| `marketdata__mode` | `sample` selects fixed quotes. Omission preserves the legacy `iex` client. |
| `iex__uri`, `iex__token` | Required only for a separately supplied IEX-compatible API in `iex` mode. |

Sample mode supports TSLA ($100), AAPL ($150), BTCUSD ($40,000) and ETHUSD ($2,000). These are synthetic values. Use a separate database for other providers so sample symbols and prices cannot affect an existing game.

- **Connected but commands are silent** — Check the message prefix, channel permissions and [Message Content intent](https://docs.discord.com/developers/events/gateway#message-content-intent). A successful DM alone does not verify guild message access. A Gateway 4014 error can indicate a disabled privileged intent.
- **No quotes** — Check the mode and symbol. [IEX Cloud retired in 2024](https://www.alphavantage.co/iexcloud_shutdown_analysis_and_migration/). An Alpha Vantage key will not work with these routes. For another compatible feed, confirm display rights, attribution and rate limits. If throttled, stop retrying and wait for the provider's retry window.
- **SQLite cannot open the file** — Check the parent directory and write access. For containers keep the file under `/data`. See [hosting and recovery](hosting.md).
- **Configuration errors** — Use double underscores in environment variables and colons in user secrets. Keep real credentials out of commits, issue reports and logs. Share `docker compose config --quiet` results instead of the rendered configuration, which may include tokens.
