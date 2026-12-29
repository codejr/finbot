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
2. On the **Bot** page, enable **Message Content Intent** under **Privileged Gateway Intents**. The worker still requests this intent to support commands starting with `!`. Member and presence intents are unnecessary.
3. Under **Installation**, configure **Guild Install** with the `bot` scope and **View Channels**, **Send Messages** and **Embed Links** permissions. Discord includes [`applications.commands` with the `bot` scope](https://docs.discord.com/developers/interactions/application-commands#authorizing-your-application). Use the install link to add the bot to a server you manage. Allow players to **Use Application Commands** in the test channel.
4. Choose **one** of the run methods below. Running two processes with the same token can cause duplicate trades.

The worker receives events over the Discord Gateway. It needs outbound connectivity. Leave **Interactions Endpoint URL** blank. When Discord connects, Finbot replaces this application's global slash commands with the current set. Once registration succeeds, it removes this application's server-specific slash commands so old versions cannot hide the global ones. User and message context menus are preserved.

For fast updates during development, use a separate test application and register commands in one server. Enable **Developer Mode** in Discord's advanced settings, then right-click the server and select **Copy Server ID**. Set `discord__guildId` in Compose's `.env` or run the following before starting the SDK worker.

```sh
dotnet user-secrets set "discord:guildId" "<test-server-id>" --project src/Finbot.Service
```

With a test server ID, Finbot replaces slash commands only in that server. Global commands and other servers stay untouched. Keep the test application separate from the production bot.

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

Wait for `is connected!` and `Registered 11 slash commands` in the logs. Type `/` in the test channel, choose Finbot's command and fill in its options. Sample symbols autocomplete as you type. Finbot immediately acknowledges each slash command with Discord's loading indicator, then updates the same reply with the result or error. In a server, quotes and `!` replies appear in the channel. Other slash replies are visible only to the caller.

On a fresh account, run **one command per row**. Both forms use the same portfolio, keyed by Discord user ID across servers.

| Slash command | Message command and alias | Expected result with sample prices |
| --- | --- | --- |
| `/help` | `!help` | Command guide |
| `/price symbol:TSLA` | `!price TSLA` (`!p`) | A $100 unit price |
| `/pricecrypto symbol:BTCUSD` | `!pricecrypto BTCUSD` (`!pc`) | A $40,000 unit price |
| `/buy symbol:TSLA quantity:2` | `!buy TSLA 2` (`!b`) | Two shares for $200 |
| `/buycrypto symbol:BTCUSD quantity:0.125` | `!buycrypto BTCUSD 0.125` (`!bc`) | A fractional holding for $5,000 |
| `/portfolio` | `!portfolio` (`!pf`) | $94,800 cash, $100,000 total value and $0 unrealized profit |
| `/sell symbol:TSLA quantity:1` | `!sell TSLA 1` | One share left |
| `/sellcrypto symbol:BTCUSD` | `!sellcrypto BTCUSD` (`!sc`) | All Bitcoin sold |
| `/liquidate confirm:True` | `!liquidate` (`!sellall`) | Remaining share sold, cash back to $100,000 |

Restart the worker before the sale and check `/portfolio` again to verify persistence. Try `/buy symbol:UNKNOWN quantity:1` and `/liquidate confirm:False` to check that each rejection leaves the account unchanged. See the [trading rules](trading.md) for pricing, precision and liquidation. Currency formatting depends on the host locale.

Use `/portfolio user:@player` or `!portfolio @player` to view another player. Omit the quantity to sell an entire position. Only the bot owner can run `/setbalance user:@player balance:50000 confirm:True` or `/forceliquidate user:@player confirm:True`. The equivalent owner messages `!setbalance @player 50000` (`!sb`) and `!liquidate @player` take effect immediately.

## Configuration and troubleshooting

| Environment variable | Meaning |
| --- | --- |
| `database__name` | SQLite file path, required. Compose defaults to `/data/finbot.db`. |
| `discord__token` | Raw Discord bot token, required for a connected worker. |
| `discord__guildId` | Optional numeric test server ID. Leave empty to register commands globally. |
| `marketdata__mode` | `sample` selects fixed quotes. Omission preserves the legacy `iex` client. |
| `iex__uri`, `iex__token` | Required only for a separately supplied IEX-compatible API in `iex` mode. |

Sample mode supports TSLA ($100), AAPL ($150), BTCUSD ($40,000) and ETHUSD ($2,000). These are synthetic values. Use a separate database for other providers so sample symbols and prices cannot affect an existing game.

- **No slash commands** — Check the registration log, the target server ID and the bot installation. Global updates can take time to appear. Reopen Discord, check **Server Settings → Integrations** for command restrictions and verify **Use Application Commands** for the player's role and channel.
- **Discord says the application did not respond** — Check the worker logs, confirm the bot is connected and leave **Interactions Endpoint URL** blank. Check `/portfolio` before repeating any trade whose reply failed.
- **No response to `!`** — Check the message prefix, channel permissions and [Message Content intent](https://docs.discord.com/developers/events/gateway#message-content-intent). A successful DM alone does not verify guild message access. A Gateway 4014 error can indicate a disabled privileged intent.
- **No quotes** — Check the mode and symbol. [IEX Cloud retired in 2024](https://www.alphavantage.co/iexcloud_shutdown_analysis_and_migration/). An Alpha Vantage key will not work with these routes. For another compatible feed, confirm display rights, attribution and rate limits. If throttled, stop retrying and wait for the provider's retry window.
- **SQLite cannot open the file** — Check the parent directory and write access. For containers keep the file under `/data`. See [hosting and recovery](hosting.md).
- **Configuration errors** — Use double underscores in environment variables and colons in user secrets. Keep real credentials out of commits, issue reports and logs. Share `docker compose config --quiet` results instead of the rendered configuration, which may include tokens.
