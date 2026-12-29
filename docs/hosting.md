# Hosting and recovering a development game

For Fly.io, follow the [single-worker deployment and recovery guide](fly.md). The instructions below use Docker Compose on a Linux host.

For a small group, use one Linux worker with a persistent disk. A [DigitalOcean Basic Droplet](https://www.digitalocean.com/pricing/droplets) with 1 GiB RAM and 25 GiB SSD is about $6/month before optional backups, tax, traffic overages and data subscriptions. Check pricing before deployment. The worker needs outbound Discord access and stays running without HTTP requests.

An offline sizing check on .NET 11 peaked near 156 MiB with 1,000 portfolios and 20,000 positions. The SQLite file was about 1.1 MiB. This excluded the live Discord connection, host OS and container build. Check `docker stats --no-stream` and available disk under actual load before choosing a smaller host.

## Run one instance

Follow the [development guide](development.md) to install the test bot and prepare a private `.env`. Sample mode is for test games. Review [outstanding trading and provider issues](https://github.com/codejr/finbot/issues/42) before hosting a shared competition.

```sh
docker compose config --quiet
docker compose up -d --build finbot
docker compose logs --tail 50 finbot
docker compose ps
```

Look for a successful Discord connection and try `!help`. Compose retries failed exits up to three times. Keep the Compose project name stable across updates so it reuses the same named volume. The runtime uses a non-root user, and SQLite needs write access to the entire `/data` directory for its sidecar files.

## Manual backup and restore

These commands use the default `/data/finbot.db` and a **stopped** worker. Install the SQLite CLI on the host. Keep backups private and copy them off the host. For online backups, use the [SQLite backup API](https://sqlite.org/backup.html) so that writes in the journal are included.

```sh
docker compose stop finbot
backup=$(mktemp -d)
docker cp "$(docker compose ps --all --quiet finbot):/data/." "$backup/"
sqlite3 -readonly "$backup/finbot.db" ".backup '$backup/restore.db'"
sqlite3 -readonly "$backup/restore.db" 'PRAGMA integrity_check; PRAGMA foreign_key_check;'
docker compose start finbot
```

The check should print only `ok`. Save the self-contained `restore.db` off-host. Test recovery into a separate, empty volume before relying on it. The example below uses a new Compose project name to isolate the restore. Choose an unused name for each rehearsal.

```sh
docker compose -p finbot-restore run -T --rm --build --no-deps --entrypoint sh finbot \
  -c 'test -z "$(ls -A /data)" && cat > /data/finbot.db' < "$backup/restore.db"
docker compose -p finbot-restore run --rm finbot --migrate
```

The first command refuses to overwrite a nonempty volume. Never start the restored worker while the original is connected.

## Updating and rolling back

Record the running revision and make a verified backup first. For an existing game, [check for conflicting accounts or positions](trading.md#upgrade-an-existing-game) on a copy. Stop the old worker before starting the new one. Rebuild at the chosen revision, run `docker compose run --rm finbot --migrate`, then repeat the connection and portfolio checks above.

If startup fails, stop the new container and rebuild the previous revision. If a migration changed the schema incompatibly, restore the pre-upgrade database into a fresh volume before starting that revision. Retain the failed volume for investigation. A restore discards trades made since the backup.
