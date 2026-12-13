#!/usr/bin/env bash
# Deploy CodeBench from GHCR on this machine (build plan 3.6, guide 06 "Deploying to your own machine").
#
#   ./deploy/update.sh                     # latest
#   ./deploy/update.sh <commit-sha>        # pin, or roll back: images are tagged with the full commit SHA
#   ./deploy/update.sh --previous          # roll back to the deploy before the current one (deploy/deploy-history.log)
#   ./deploy/update.sh <sha> --sandbox-tag <sha>   # also pin the sandbox image (default: SANDBOX_TAG from .env, else latest)
#   ./deploy/update.sh --dry-run ...       # print the commands, change nothing
#
# Steps: GHCR login (only if GHCR_READ_TOKEN is set) → pull → migrate + seed (a failed migration stops here, before
# the new API starts) → up --wait (all services healthy/running) → /health → prune dangling images → history.
# Uses deploy/.env and the base compose file (no dev ports) with the app + grading profiles.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
env_file="$here/.env"
history="$here/deploy-history.log"
compose=(docker compose -f "$here/docker-compose.yml" --env-file "$env_file" --profile app --profile grading)

tag=""; sandbox_tag=""; dry_run=false; previous=false
while [ $# -gt 0 ]; do
  case "$1" in
    --dry-run) dry_run=true ;;
    --previous) previous=true ;;
    --sandbox-tag) shift; sandbox_tag="${1:?--sandbox-tag needs a value}" ;;
    -h|--help) sed -n '2,13p' "$0"; exit 0 ;;
    -*) echo "unknown option $1" >&2; exit 2 ;;
    *) [ -z "$tag" ] || { echo "one tag only" >&2; exit 2; }; tag="$1" ;;
  esac
  shift
done

run() { if $dry_run; then printf '+ %s\n' "$*"; else "$@"; fi; }
valid_tag() { [ "$1" = latest ] || [[ "$1" =~ ^[0-9a-f]{40}$ ]]; }

[ -f "$env_file" ] || { echo "deploy/.env missing - copy deploy/.env.example and fill it in" >&2; exit 1; }
# Read only the keys we need from .env (never source it whole: values are for compose, not this shell).
env_value() { sed -n "s/^$1=\([^#[:space:]]*\).*/\1/p" "$env_file" | tail -n 1; }

if $previous; then
  [ -z "$tag" ] || { echo "--previous takes no tag" >&2; exit 2; }
  [ -f "$history" ] && [ "$(wc -l < "$history")" -ge 2 ] || { echo "no previous deploy in deploy/deploy-history.log" >&2; exit 1; }
  line="$(tail -n 2 "$history" | head -n 1)"
  tag="$(printf '%s' "$line" | sed -n 's/.*revision=\([0-9a-f]\{40\}\).*/\1/p')"
  [ -n "$sandbox_tag" ] || sandbox_tag="$(printf '%s' "$line" | sed -n 's/.*sandbox_tag=\([^ ]*\).*/\1/p')"
  echo "rolling back to $tag (from: $line)"
fi

tag="${tag:-latest}"
sandbox_tag="${sandbox_tag:-$(env_value SANDBOX_TAG)}"; sandbox_tag="${sandbox_tag:-latest}"
valid_tag "$tag" || { echo "tag must be 'latest' or a full 40-character commit SHA (got '$tag')" >&2; exit 2; }
valid_tag "$sandbox_tag" || { echo "sandbox tag must be 'latest' or a full 40-character commit SHA (got '$sandbox_tag')" >&2; exit 2; }
export TAG="$tag" SANDBOX_TAG="$sandbox_tag"   # the shell environment beats --env-file in compose

owner="$(env_value GHCR_OWNER)"; [ -n "$owner" ] || { echo "GHCR_OWNER missing in deploy/.env" >&2; exit 1; }
echo "Deploying ghcr.io/${owner}/codebench-*:${TAG} (sandbox :${SANDBOX_TAG})$($dry_run && echo ' - dry run')"

# 1. Registry login - only when a read token is configured (public packages need none). Piped, never echoed.
if [ -n "$(env_value GHCR_READ_TOKEN)" ]; then
  if $dry_run; then echo "+ docker login ghcr.io -u <GHCR_USERNAME> --password-stdin   (token from deploy/.env)"
  else env_value GHCR_READ_TOKEN | docker login ghcr.io -u "$(env_value GHCR_USERNAME)" --password-stdin > /dev/null; fi
fi

# The worker pulls the sandbox image inside sandbox-daemon with GHCR_USERNAME / GHCR_READ_TOKEN; check it is reachable
# now rather than leave the worker waiting for an image it can never get.
sandbox_image="ghcr.io/${owner}/codebench-sandbox-algorithms:${SANDBOX_TAG}"
if ! $dry_run && ! docker manifest inspect "$sandbox_image" > /dev/null 2>&1; then
  echo "cannot read $sandbox_image - set GHCR_USERNAME + GHCR_READ_TOKEN (read:packages) in deploy/.env, or make the package public" >&2
  exit 1
fi

# 2. Pull everything the two profiles run (app images at TAG, infrastructure images as pinned in the compose file).
run "${compose[@]}" pull --quiet

# 3. Migrate + seed as its own step: same image as the API (--migrate --seed); the seeder is insert-only.
run "${compose[@]}" run --rm api-migrate

# 4. Start / replace containers and wait until every service is healthy or running.
run "${compose[@]}" up -d --remove-orphans --wait --wait-timeout 300

# 5. The API answers through Traefik.
api_url="$(env_value API_URL)"; api_url="${api_url:-http://api.codebench.localhost}"
run curl --fail --silent --show-error --retry 20 --retry-delay 3 --retry-all-errors -o /dev/null "$api_url/health"

# 6. Dangling layers only: earlier SHA-tagged images stay for rollback.
run docker image prune -f

# 7. History: what `latest` resolved to, so `--previous` and `update.sh <sha>` can return to it.
if ! $dry_run; then
  revision="$(docker image inspect "ghcr.io/${owner}/codebench-api:${TAG}" \
    --format '{{ index .Config.Labels "org.opencontainers.image.revision" }}' 2> /dev/null || true)"
  if [ -z "$revision" ] && [ "$TAG" != latest ]; then revision="$TAG"; fi   # a SHA tag is the revision
  printf '%s tag=%s revision=%s sandbox_tag=%s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$TAG" "${revision:-unknown}" "$SANDBOX_TAG" >> "$history"
  echo "Deployed revision ${revision:-unknown}. Roll back with: ./deploy/update.sh --previous"
fi
