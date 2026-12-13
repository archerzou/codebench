#!/usr/bin/env bash
# Deploy CodeBench from GHCR on this machine (build plan 3.6, guide 06 "Deploying to your own machine").
#
#   ./deploy/update.sh                     # latest
#   ./deploy/update.sh <commit-sha>        # pin, or roll back: images are tagged with the full commit SHA
#   ./deploy/update.sh --previous          # back to what ran before the last deploy attempt (deploy/deploy-history.log)
#   ./deploy/update.sh <sha> --sandbox-tag <sha>   # also pin the sandbox image (default: SANDBOX_TAG from .env, else latest)
#   ./deploy/update.sh --dry-run ...       # print the commands, change nothing
#
# Steps: GHCR login (only if GHCR_READ_TOKEN is set) → resolve the sandbox tag to its commit SHA → note what is running
# now → pull → migrate + seed (a failed migration stops before the new API starts) → up --wait → /health → prune
# dangling images. Every attempt is appended to deploy/deploy-history.log with status=ok|failed and before=<what was
# running>, so `--previous` has a target even when the health check of a new deploy failed.
# Uses deploy/.env and the base compose file (no dev ports) with the app + grading profiles.
set -euo pipefail

here="$(cd "$(dirname "$0")" && pwd)"
env_file="$here/.env"
history="$here/deploy-history.log"
compose=(docker compose -f "$here/docker-compose.yml" --env-file "$env_file" --profile app --profile grading)
health_url_override="${DEPLOY_HEALTH_URL:-}"   # e.g. another host; tests use it to simulate a failing health check

tag=""; sandbox_tag=""; dry_run=false; previous=false
while [ $# -gt 0 ]; do
  case "$1" in
    --dry-run) dry_run=true ;;
    --previous) previous=true ;;
    --sandbox-tag) shift; sandbox_tag="${1:?--sandbox-tag needs a value}" ;;
    -h|--help) sed -n '2,15p' "$0"; exit 0 ;;
    -*) echo "unknown option $1" >&2; exit 2 ;;
    *) [ -z "$tag" ] || { echo "one tag only" >&2; exit 2; }; tag="$1" ;;
  esac
  shift
done

run() { if $dry_run; then printf '+ %s\n' "$*"; else "$@"; fi; }
is_sha() { [[ "$1" =~ ^[0-9a-f]{40}$ ]]; }
valid_tag() { [ "$1" = latest ] || is_sha "$1"; }

[ -f "$env_file" ] || { echo "deploy/.env missing - copy deploy/.env.example and fill it in" >&2; exit 1; }

# One value from deploy/.env, read the way compose reads it (never sourced: the values are for compose, not this shell):
# surrounding whitespace trimmed, "double" / 'single' quoted values up to the closing quote, otherwise the text up to an
# inline comment (a '#' after whitespace).
env_value() {
  local line value
  line="$(grep -E "^[[:space:]]*$1[[:space:]]*=" "$env_file" | tail -n 1)" || true
  [ -n "$line" ] || { printf ''; return; }
  value="${line#*=}"
  value="${value#"${value%%[![:space:]]*}"}"   # trim leading whitespace
  case "$value" in
    \"*) value="${value#\"}"; value="${value%%\"*}" ;;
    \'*) value="${value#\'}"; value="${value%%\'*}" ;;
    *)   value="$(printf '%s' "$value" | sed -E 's/[[:space:]]+#.*$//; s/[[:space:]]+$//')" ;;
  esac
  printf '%s' "$value"
}

# What runs now: the api container's revision label and the worker's sandbox image tag (empty when nothing runs).
running_revision() {
  local id; id="$("${compose[@]}" ps -q api 2> /dev/null || true)"
  [ -n "$id" ] && docker inspect "$id" --format '{{ index .Config.Labels "org.opencontainers.image.revision" }}' 2> /dev/null || true
}
running_sandbox_tag() {
  local id; id="$("${compose[@]}" ps -q worker 2> /dev/null || true)"
  [ -n "$id" ] && docker inspect "$id" --format '{{ range .Config.Env }}{{ println . }}{{ end }}' 2> /dev/null \
    | sed -n 's/^Sandbox__Images__algorithms=.*:\([^:]*\)$/\1/p' || true
}

if $previous; then
  [ -z "$tag" ] || { echo "--previous takes no tag" >&2; exit 2; }
  [ -s "$history" ] || { echo "no deploy history in deploy/deploy-history.log" >&2; exit 1; }
  last="$(tail -n 1 "$history")"
  tag="$(printf '%s' "$last" | sed -n 's/.* before=\([^ ]*\).*/\1/p')"
  sandbox_from_history="$(printf '%s' "$last" | sed -n 's/.* before_sandbox=\([^ ]*\).*/\1/p')"
  if [ -z "$tag" ]; then   # an entry written before status/before existed: the line before it is the previous deploy
    [ "$(wc -l < "$history")" -ge 2 ] || { echo "no previous deploy in deploy/deploy-history.log" >&2; exit 1; }
    line="$(tail -n 2 "$history" | head -n 1)"
    tag="$(printf '%s' "$line" | sed -n 's/.* revision=\([^ ]*\).*/\1/p')"
    sandbox_from_history="$(printf '%s' "$line" | sed -n 's/.* sandbox_tag=\([^ ]*\).*/\1/p')"
  fi
  # Never fall back to `latest` here: a rollback that can't name its target must stop.
  is_sha "$tag" || { echo "cannot roll back: the previous revision is '${tag:-unknown}', not a commit SHA (deploy/deploy-history.log)" >&2; exit 1; }
  [ -n "$sandbox_tag" ] || sandbox_tag="$sandbox_from_history"
  echo "rolling back to $tag"
fi

tag="${tag:-latest}"
sandbox_tag="${sandbox_tag:-$(env_value SANDBOX_TAG)}"; sandbox_tag="${sandbox_tag:-latest}"
valid_tag "$tag" || { echo "tag must be 'latest' or a full 40-character commit SHA (got '$tag')" >&2; exit 2; }
valid_tag "$sandbox_tag" || { echo "sandbox tag must be 'latest' or a full 40-character commit SHA (got '$sandbox_tag')" >&2; exit 2; }

owner="$(env_value GHCR_OWNER)"; [ -n "$owner" ] || { echo "GHCR_OWNER missing in deploy/.env" >&2; exit 1; }

# 1. Registry login - only when a read token is configured (public packages need none). Piped, never echoed.
if [ -n "$(env_value GHCR_READ_TOKEN)" ]; then
  if $dry_run; then echo "+ docker login ghcr.io -u <GHCR_USERNAME> --password-stdin   (token from deploy/.env)"
  else env_value GHCR_READ_TOKEN | docker login ghcr.io -u "$(env_value GHCR_USERNAME)" --password-stdin > /dev/null; fi
fi

# 2. The sandbox image, resolved to the commit it was built from. The worker pulls sandbox images only at start-up, so
#    a moving tag (latest) would leave a reused worker on the old image; with the SHA in its configuration, a new sandbox
#    image changes the worker's environment and compose recreates it. Also proves the worker will be able to pull it.
sandbox_image="ghcr.io/${owner}/codebench-sandbox-algorithms"
if $dry_run; then
  echo "+ docker pull ${sandbox_image}:${sandbox_tag}   (resolve to its revision SHA)"
else
  if ! docker pull --quiet "${sandbox_image}:${sandbox_tag}" > /dev/null 2>&1; then
    echo "cannot pull ${sandbox_image}:${sandbox_tag} - set GHCR_USERNAME + GHCR_READ_TOKEN (read:packages) in deploy/.env, or make the package public" >&2
    exit 1
  fi
  if ! is_sha "$sandbox_tag"; then
    resolved="$(docker image inspect "${sandbox_image}:${sandbox_tag}" --format '{{ index .Config.Labels "org.opencontainers.image.revision" }}' 2> /dev/null || true)"
    is_sha "$resolved" || { echo "${sandbox_image}:${sandbox_tag} has no revision label - pin it with --sandbox-tag <sha>" >&2; exit 1; }
    sandbox_tag="$resolved"
  fi
fi
export TAG="$tag" SANDBOX_TAG="$sandbox_tag"   # the shell environment beats --env-file in compose
echo "Deploying ghcr.io/${owner}/codebench-*:${TAG} (sandbox :${SANDBOX_TAG})$($dry_run && echo ' - dry run')"

# 3. What runs now - the recovery target, recorded whether this attempt succeeds or fails.
before="$(running_revision)"; before="${before:-none}"
before_sandbox="$(running_sandbox_tag)"; before_sandbox="${before_sandbox:-none}"
record() {   # status
  $dry_run && return 0
  local revision
  revision="$(docker image inspect "ghcr.io/${owner}/codebench-api:${TAG}" \
    --format '{{ index .Config.Labels "org.opencontainers.image.revision" }}' 2> /dev/null || true)"
  if ! is_sha "$revision" && is_sha "$TAG"; then revision="$TAG"; fi   # a SHA tag is the revision
  printf '%s status=%s tag=%s revision=%s sandbox_tag=%s before=%s before_sandbox=%s\n' \
    "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$1" "$TAG" "${revision:-unknown}" "$SANDBOX_TAG" "$before" "$before_sandbox" >> "$history"
}
trap 'status=$?; if [ $status -ne 0 ]; then record failed; echo "deploy FAILED (exit $status); what ran before: $before - ./deploy/update.sh --previous" >&2; fi' EXIT

# 4. Pull everything the two profiles run (app images at TAG, infrastructure images as pinned in the compose file).
run "${compose[@]}" pull --quiet

# 5. Migrate + seed as its own step: same image as the API (--migrate --seed); the seeder is insert-only.
run "${compose[@]}" run --rm api-migrate

# 6. Start / replace containers and wait until every service is healthy or running.
run "${compose[@]}" up -d --remove-orphans --wait --wait-timeout 300

# 7. The API answers through Traefik.
api_url="$(env_value API_URL)"; api_url="${health_url_override:-${api_url:-http://api.codebench.localhost}}"
run curl --fail --silent --show-error --retry 20 --retry-delay 3 --retry-all-errors -o /dev/null "${api_url%/health}/health"

# 8. Dangling layers only: earlier SHA-tagged images stay for rollback.
run docker image prune -f > /dev/null

record ok
trap - EXIT
$dry_run || echo "Deployed $(tail -n 1 "$history" | sed -n 's/.* revision=\([^ ]*\).*/\1/p') (before: $before). Roll back with: ./deploy/update.sh --previous"
