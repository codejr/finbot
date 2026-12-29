# Run Finbot on Fly.io

The checked-in [fly.toml](../fly.toml) runs one .NET worker in Ashburn (`iad`) with fixed sample prices. It connects outbound to Discord and exposes no HTTP service. The `always` restart policy lets the worker recover without incoming web traffic. **Run only one copy per bot token.** Two workers can process the same trade twice, and separate Fly Volumes do not share SQLite data.

One shared CPU with 512 MB of memory costs about $3.69 for 30 days in `iad`. A 1 GB volume adds $0.15, for **about $3.84 before traffic, builds, extra backups and taxes**. Check [Fly pricing and plan limits](https://docs.fly.io/about/pricing) and your organization's remaining allowance. Storage can still incur charges while the worker is stopped.

## First deployment

1. [Install flyctl](https://docs.fly.io/flyctl/install) and run `fly auth login` if needed. If Bash cannot find `fly` after installation, open a new terminal or run `export PATH="$HOME/.fly/bin:$PATH"`.
2. [Set up a Discord test bot](development.md#connect-a-development-server), enable Message Content Intent and invite the bot to a private test server. Stop any local copy using its token.
3. Use Bash from the repository root. Choose a globally unique app name. The commands pass it explicitly so you can use the same configuration for your own account. Change `primary_region` before the first deployment if needed.

```bash
fly auth whoami
read -rp 'Fly app name: ' APP
fly config validate --strict --app "$APP"
fly apps create "$APP"
```

Choose the organization that should pay for the resources. Proceed only after creation succeeds. In a new shell, set `APP` to the existing app name and skip creation.

Stage the Discord token as a [Fly secret](https://docs.fly.io/apps/secrets). The hidden prompt keeps it out of shell history. Run this block again to rotate the token, then redeploy. Fly does not load the Compose `.env` file.

```bash
(
  set +x
  read -rsp 'Discord bot token: ' token
  printf '\n'
  test -n "$token" || exit 1
  printf 'discord__token=%s\n' "$token" | fly secrets import --stage --app "$APP"
)
fly secrets list --app "$APP"
```

Confirm that `discord__token` is listed. Deploy with the remote builder, even if Docker is unavailable locally.

```bash
fly deploy --app "$APP" --remote-only --ha=false
fly status --app "$APP"
fly volumes list --app "$APP"
fly logs --app "$APP" --no-tail
```

On first deploy Fly [creates a volume](https://docs.fly.io/launch/volume-storage) named `finbot_data` at `/data`. The worker migrates `/data/finbot.db` on startup, before connecting to Discord. Keep migrations here because a [Fly release command](https://docs.fly.io/reference/configuration#the-deploy-section) runs on a separate Machine without this volume.

## Check the worker and storage

- Verify one started Machine with one attached volume in the same region. Record their IDs below. The `--ha=false` flag prevents spare Machines on initial deployment. It does not remove existing replicas.
- Look for the sample prices message and `is connected!` in the logs. A started Machine alone does not establish that Discord login succeeded.
- On a fresh test account send `!help`, `!buy TSLA 2` and `!portfolio`. Expect $99,800 cash and $100,000 total value. Restart and confirm that `!portfolio` still shows the same holding and balance.

```bash
read -rp 'Machine ID: ' MACHINE
read -rp 'Volume ID: ' VOLUME
fly machine restart "$MACHINE" --app "$APP"
fly logs --app "$APP" --no-tail
```

If startup loops, check the secret name, Discord intent and volume attachment. The container runs as a non-root user and must be able to write the database and journal files in `/data`. If holdings unexpectedly disappear, stop trading and verify the volume ID before continuing. See [Discord troubleshooting](development.md#configuration-and-troubleshooting) and [SQLite upgrade conflicts](trading.md#upgrade-an-existing-game).

## Back up and update

New volumes have daily [Fly snapshots](https://docs.fly.io/volumes/snapshots) with five days of retention. Take an extra snapshot before deploying an update. Plan a short maintenance window, stop new trades and record the current image reference and a representative portfolio. Check the Machine and volume IDs again before stopping the worker.

```bash
fly releases --app "$APP" --image
fly status --app "$APP"
fly volumes list --app "$APP"
fly machine stop "$MACHINE" --app "$APP" --wait-timeout 60s
fly volumes snapshots create "$VOLUME" --app "$APP"
fly volumes snapshots list "$VOLUME" --app "$APP"
```

Wait for the new snapshot to reach `created` and record its ID. Snapshot creation is asynchronous. If you only wanted a backup, run `fly machine start "$MACHINE" --app "$APP" --wait` and verify the bot. Keep independent backups for valuable games. Automated off-site SQLite backups are tracked in [#25](https://github.com/codejr/finbot/issues/25).

To update, deploy the tested revision from the repository root with the original volume attached. Keep trades paused until the checks pass.

```bash
fly deploy --app "$APP" --remote-only --ha=false --update-only
fly status --app "$APP"
fly volumes list --app "$APP"
```

If the Machine remains stopped, start it with the command above. Verify the original volume, Discord login and recorded portfolio before resuming trades.

## Roll back

Select the previous revision's `fly.toml` and the full image reference recorded before the update. Choose the recovery path based on schema compatibility.

```bash
read -rp 'Previous image reference: ' IMAGE
```

### Compatible database

Redeploy the previous image to keep current holdings. Repeat the worker and storage checks.

```bash
fly deploy --app "$APP" --image "$IMAGE" --ha=false --update-only
```

### Incompatible database

**Restoring a snapshot loses all later trades.** Keep the original volume for investigation. Stop the failed worker and confirm it is stopped. Select the previous image without starting it against the incompatible database. Skip the image change if that image is already selected.

```bash
fly machine stop "$MACHINE" --app "$APP" --wait-timeout 60s
fly machine update "$MACHINE" --app "$APP" --image "$IMAGE" --skip-start
fly volumes snapshots list "$VOLUME" --app "$APP"
```

With the original Machine still stopped, [clone it from the recorded snapshot](https://docs.fly.io/flyctl/machine-clone). This starts a replacement with a new volume. Omitting the snapshot flag would create an empty database.

```bash
read -rp 'Pre-upgrade snapshot ID: ' SNAPSHOT
fly machine clone "$MACHINE" --app "$APP" --from-snapshot "${SNAPSHOT:?Snapshot ID required}"
fly status --app "$APP"
fly volumes list --app "$APP"
fly logs --app "$APP" --no-tail
```

Verify the restored portfolio and repeat the restart check using the **new** IDs. Keep the old Machine stopped. Before the next deployment, retire the superseded Machine so only the replacement can run. Review unused volumes and their storage charges separately after verifying recovery.
