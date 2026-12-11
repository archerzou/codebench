#!/usr/bin/env bash
# Hostile-submission suite (build plan 2.10, SB-06, guide 06):
#
#   ./scripts/test-sandbox.sh <image> [cases-dir]
#   ./scripts/test-sandbox.sh codebench-sandbox-algorithms:test tests/hostile-submissions
#
# Grades every <case>/Solution.cs with the worker's own SandboxRunner (tests/Worker.IntegrationTests/Sandbox/
# HostileSubmissionsTests) — so each container gets exactly the worker's flags, by construction, with the Sandbox
# settings of src/Worker/appsettings.json (+ Sandbox__* env overrides, e.g. Sandbox__Runtime=runsc) — and compares the
# verdict, messages and wall time with <case>/expected.json. Exit code non-zero on any mismatch or leftover container.
#
# Docker: the local engine, or CODEBENCH_TEST_DOCKER_HOST (e.g. tcp://localhost:2375 for the dev sandbox-daemon).
# Works in Git Bash, WSL and CI (ubuntu).
set -euo pipefail

if [[ $# -lt 1 || $# -gt 2 ]]; then
  echo "usage: $0 <image> [cases-dir]" >&2
  exit 2
fi

image="$1"
cases="${2:-tests/hostile-submissions}"
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

if [[ ! -d "$cases" ]]; then
  echo "cases directory '$cases' not found" >&2
  exit 2
fi

# The CLI checks talk to the same engine as the tests: CODEBENCH_TEST_DOCKER_HOST when set (see SandboxEnvironment),
# else the CLI's own default.
sandbox_docker() {
  if [[ -n "${CODEBENCH_TEST_DOCKER_HOST:-}" ]]; then
    docker --host "$CODEBENCH_TEST_DOCKER_HOST" "$@"
  else
    docker "$@"
  fi
}

if ! sandbox_docker image inspect "$image" > /dev/null 2>&1; then
  echo "image '$image' not found on ${CODEBENCH_TEST_DOCKER_HOST:-the local Docker engine}; build it first, e.g.:" >&2
  echo "  docker build -f sandbox-images/algorithms.Dockerfile -t $image ." >&2
  exit 2
fi

# dotnet on Windows needs a Windows path; `pwd -W` exists only in Git Bash/MSYS.
cases_abs="$(cd "$cases" && (pwd -W 2> /dev/null || pwd))"

echo "Hostile suite: image $image, cases $cases_abs"
status=0
CODEBENCH_TEST_SANDBOX_IMAGE="$image" CODEBENCH_HOSTILE_DIR="$cases_abs" \
  dotnet test "$root/tests/Worker.IntegrationTests/Worker.IntegrationTests.csproj" -c Release \
    --filter "FullyQualifiedName~Worker.IntegrationTests.Sandbox.HostileSubmissionsTests" \
    --logger "console;verbosity=detailed" || status=$?

# SB-03: nothing may outlive its case (each case also asserts this for its own container).
leftovers="$(sandbox_docker ps -aq --filter "ancestor=$image" --filter "label=codebench.submission")"
if [[ -n "$leftovers" ]]; then
  echo "leftover sandbox containers from $image:" >&2
  sandbox_docker ps -a --filter "ancestor=$image" --filter "label=codebench.submission" >&2
  status=1
fi

if [[ $status -eq 0 ]]; then
  echo "Hostile suite passed."
else
  echo "Hostile suite FAILED (see the per-case lines above: case: verdict in seconds (expected …))." >&2
fi

exit $status
