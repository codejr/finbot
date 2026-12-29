# Trading rules and SQLite upgrades

## How orders work

Each Discord user has one account across servers. A new player starts with $100,000 in virtual cash. The owner can set a nonnegative cash balance, including on a new account.

- A position belongs to one account and is identified by both security type and ticker. Finbot trims surrounding whitespace and uppercases the ticker. Symbols must use printable ASCII without spaces. A stock and a crypto pair can share a ticker.
- Buys require a positive quantity. Stocks trade in whole shares and crypto supports fractions. Omit the quantity on a sell to close the position. Zero, negative and excessive sales fail. Spending exactly the available cash is allowed.
- A trade needs a positive price for the requested ticker and type. A failed quote leaves the account unchanged. Liquidation needs prices for **every** holding. You can still trade an individually priced asset during a partial outage.
- Portfolio views refresh quotes without saving them. An unavailable position has no current valuation and the portfolio totals are withheld. A stored price from an earlier trade is never used as a fallback. The current feed contract has no quote timestamp, so [freshness checks](https://github.com/codejr/finbot/issues/13) remain separate work.

## Money and profit

Quantities, prices, cash and average costs use .NET `decimal` (28–29 significant digits, up to 28 fractional places), stored as SQLite text. The service keeps sub-cent amounts. Currency formatting rounds for display only. Products and divisions use decimal arithmetic with rounding to the nearest representable value, ties to even. Finbot rejects a trade if its value rounds to zero, the calculation overflows or a cash or quantity change would lose precision when added or subtracted.

The first purchase sets the average cost to its execution price. A further buy sets it to `(old quantity × old average + purchase cost) / new quantity`. Partial sales preserve the average. Each position contributes `quantity × (current price − average cost)` to unrealized profit or loss. Cash contributes to market value only.

For example, buy three shares at $100 and one at $140. The four shares now cost $110 each on average. At $140, the unrealized gain is $120. Selling one share leaves a $90 unrealized gain at that price. Adjusting cash leaves that gain unchanged.

## Concurrent commands

Each database operation owns its EF Core context. Finbot fetches quotes before opening a write transaction. SQLite serializes writers, and Finbot reads current balances and positions inside the transaction, saves all changes, then commits. A failed write rolls back the whole command. Liquidation checks the identity and quantity of each holding again. If the holdings changed while pricing, review the updated portfolio and retry.

Run one bot instance per game. Two deliveries of the same Discord message can still produce two valid orders if both are affordable. [Duplicate delivery handling](https://github.com/codejr/finbot/issues/23) is tracked separately.

## Upgrade an existing game

The `TradingInvariants` migration normalizes tickers and enforces unique accounts and positions. **Stop the worker and make a verified private [backup](hosting.md#manual-backup-and-restore) first.** Keep the original backup unchanged. Rehearse the upgrade on a separate copy with Docker as described in the backup guide or with the SDK from the repository root.

```sh
dotnet run --project src/Finbot.Service -- --migrate --database:name /absolute/path/to/copy.db
```

If the migration reports invalid or conflicting keys, it stops before rewriting those records. On the copy, use the SQLite CLI to identify the affected IDs.

```sql
SELECT trim(DiscordUserId) AS UserId, group_concat(PortfolioId) AS Accounts
FROM Portfolios
GROUP BY UserId
HAVING count(*) > 1 OR UserId IS NULL OR UserId = ''
    OR UserId GLOB '*[^0-9]*' OR UserId GLOB '0?*';

SELECT PortfolioId, SecurityType, upper(trim(Symbol, char(9,10,11,12,13,32))) AS Ticker,
       group_concat(PositionId) AS Holdings
FROM Positions
GROUP BY PortfolioId, SecurityType, Ticker
HAVING count(*) > 1 OR Ticker IS NULL OR Ticker = ''
    OR Ticker GLOB '*[^!-~]*' OR SecurityType NOT IN (0, 1);
```

Confirm ownership, balances, quantities and cost bases against reliable records. Correct mistaken IDs or tickers on the copy using the listed primary keys. Use decimal Discord IDs without leading zeroes. Security type 0 is stock and 1 is crypto. Genuine duplicates need manual reconciliation with the game owner. Do not delete an account to clear a conflict. Its positions would be deleted too.

Rerun both queries until they return no rows. Run the migration again and compare the resulting accounts and holdings with the backup and any deliberate corrections. Check the file before [switching the worker](hosting.md#updating-and-rolling-back).

```sql
PRAGMA integrity_check;
PRAGMA foreign_key_check;
```

Expect only `ok`. If any check fails, retain the original backup and keep the worker stopped until the discrepancy is resolved.
