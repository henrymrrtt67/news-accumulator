#!/usr/bin/env bash
# Nightly backup of Bullpen's data volume (news, accounts, sign-in keys). Stops the app for a few seconds so the
# SQLite files are copied in a consistent state, then starts it again. Keeps the last 14 backups on the server and,
# when BACKUP_BUCKET is set in deploy/.env, also copies each one to Oracle Object Storage (off the server).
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
exec 9>&-                         # deploys can run again; the rest doesn't touch the app

# Keep the newest 14.
ls -1t "$BACKUPS"/bullpen-*.tar.gz | tail -n +15 | xargs -r rm --
echo "Backed up to $BACKUPS/bullpen-$stamp.tar.gz"

# Off-site copy. Reads only these keys from .env (never sources it: it holds passwords).
env_value() { [ -f .env ] && grep -E "^$1=" .env | tail -n 1 | cut -d= -f2- | tr -d '\r' || true; }
bucket="$(env_value BACKUP_BUCKET)"
if [ -z "$bucket" ]; then
  echo "BACKUP_BUCKET isn't set in deploy/.env: no off-site copy."
  exit 0
fi
# The server signs in as itself (instance principal): no keys are stored here. Its policy only lets it add new
# objects to this bucket, not delete or overwrite them, and the bucket's lifecycle rule removes old ones.
docker run --rm --network host -v "$BACKUPS":/backup:ro,z \
  -e RCLONE_CONFIG_OOS_TYPE=oracleobjectstorage \
  -e RCLONE_CONFIG_OOS_PROVIDER=instance_principal_auth \
  -e RCLONE_CONFIG_OOS_NAMESPACE="$(env_value BACKUP_NAMESPACE)" \
  -e RCLONE_CONFIG_OOS_COMPARTMENT="$(env_value BACKUP_COMPARTMENT)" \
  -e RCLONE_CONFIG_OOS_REGION="$(env_value BACKUP_REGION)" \
  rclone/rclone:1 copyto --no-check-dest --oos-no-check-bucket \
  "/backup/bullpen-$stamp.tar.gz" "oos:$bucket/bullpen-$stamp.tar.gz"
echo "Copied off-site to $bucket/bullpen-$stamp.tar.gz"
