#!/usr/bin/env bash
# Deploys one commit of main on the server: updates the checkout, rebuilds the app, checks it answers, and rolls back
# to the previous build if it doesn't. GitHub Actions runs it over SSH after the tests pass (see the "Automatic
# deploys" section of docs/deploy-oracle.md); the commit comes from the SSH command. By hand:  bash deploy.sh <commit>
#
# The whole script is one { ... } block so bash reads all of it before running: `git merge` below can replace this
# file mid-run.
{
set -euo pipefail

sha="${SSH_ORIGINAL_COMMAND:-${1:-}}"
if [[ ! "$sha" =~ ^[0-9a-f]{40}$ ]]; then
  echo "Usage: deploy.sh <full 40-character commit hash>" >&2
  exit 2
fi

cd "$(dirname "$0")/.."

# One deploy (or backup) at a time.
exec 9>/tmp/bullpen-deploy.lock
flock 9

git fetch --quiet origin main
old="$(git rev-parse HEAD)"
if [ "$old" = "$sha" ]; then
  echo "Already at ${sha:0:7}; rebuilding anyway."
elif git merge-base --is-ancestor "$sha" "$old"; then
  echo "A newer commit (${old:0:7}) is already deployed; nothing to do."
  exit 0
fi
git merge --ff-only --quiet "$sha"
echo "Checkout: ${old:0:7} -> ${sha:0:7}"

cd deploy
# Keep the running build so a failed deploy can go back to it.
docker image tag bullpen-app:latest bullpen-app:previous 2>/dev/null || true
if ! docker compose build app; then   # the site stays up while this builds
  echo "Build failed; the running site is unchanged. Checkout back to ${old:0:7}." >&2
  (cd .. && git reset --quiet --keep "$old")
  exit 1
fi
docker compose up -d

# Caddy sees the Caddyfile through a bind mount that keeps pointing at the old file after git replaces it, so restart
# Caddy whenever what it sees differs from the checkout (a restart re-mounts the new file).
if ! docker compose exec -T caddy cat /etc/caddy/Caddyfile 2>/dev/null | cmp -s - Caddyfile; then
  echo "Caddyfile changed; restarting Caddy."
  docker compose restart caddy
fi

healthy() {
  # Ask the app directly from the Caddy container (the app's port isn't published).
  for _ in $(seq 1 30); do
    if docker compose exec -T caddy wget -q -O /dev/null http://app:8080/ 2>/dev/null; then return 0; fi
    sleep 3
  done
  return 1
}

if healthy; then
  docker image prune -f >/dev/null
  echo "Deployed ${sha:0:7}."
  exit 0
fi

echo "The app didn't answer within 90 seconds. Recent logs:" >&2
docker compose logs --tail 60 app >&2 || true
if docker image inspect bullpen-app:previous >/dev/null 2>&1; then
  echo "Rolling back to ${old:0:7}." >&2
  (cd .. && git reset --quiet --keep "$old")
  docker image tag bullpen-app:previous bullpen-app:latest
  docker compose up -d --no-build
fi
exit 1
}
