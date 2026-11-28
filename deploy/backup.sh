#!/usr/bin/env bash
# Nightly backup of Bullpen's data volume (news, accounts, sign-in keys). Stops the app for a few seconds so the
# SQLite files are copied in a consistent state, then starts it again. Keeps the last 14 backups.
# Install (see docs/deploy-oracle.md):  crontab -e  →  15 3 * * * bash $HOME/news-accumulator/deploy/backup.sh >> $HOME/bullpen-backup.log 2>&1
set -euo pipefail

cd "$(dirname "$0")"
BACKUPS="${BACKUP_DIR:-$HOME/bullpen-backups}"
mkdir -p "$BACKUPS"
stamp="$(date +%Y-%m-%d-%H%M)"

# Wait for any deploy in progress (deploy.sh takes the same lock).
exec 9>/tmp/bullpen-deploy.lock
flock 9

docker compose stop app
trap 'docker compose start app' EXIT
docker run --rm -v bullpen_news-db:/data:ro -v "$BACKUPS":/backup:z alpine \
  tar czf "/backup/bullpen-$stamp.tar.gz" -C /data .
docker compose start app
trap - EXIT

# Keep the newest 14.
ls -1t "$BACKUPS"/bullpen-*.tar.gz | tail -n +15 | xargs -r rm --
echo "Backed up to $BACKUPS/bullpen-$stamp.tar.gz"
