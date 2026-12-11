---
name: run-hostile-suite
description: Build a CodeBench sandbox image and run the hostile-submission suite (tests/hostile-submissions) against it with the worker's exact container flags, then report each case's verdict against expected.json. Use when the user changes Sandbox.Runner, a sandbox Dockerfile, the worker's container settings, or asks to test sandbox security.
argument-hint: [grader kind, default "algorithms"]
---

# Run the Hostile Suite

Guide 03 (threat model, hardening checklist) and guide 06 (`sandbox-images.yml`); rules SB-01..SB-06.
Every case is code **you wrote** to attack **your own** sandbox — never point this at anything else.

## Workflow

1. **Kind** — `$ARGUMENTS` or `algorithms`. Image tag: `codebench-sandbox-<kind>:test`.
2. **Build**
   ```bash
   docker build -f sandbox-images/<kind>.Dockerfile -t codebench-sandbox-<kind>:test .
   ```
   If the Dockerfile doesn't exist yet, stop: the grader isn't built (Phase 2 for `algorithms`).
3. **Runner** — `scripts/test-sandbox.sh <image> [cases-dir]` runs
   `tests/Worker.IntegrationTests/Sandbox/HostileSubmissionsTests`, which grades each case with the **worker's own
   `SandboxRunner`**. The flags are therefore exactly the worker's, by construction, with the `Sandbox` settings of
   `src/Worker/appsettings.json` and `Sandbox__*` env overrides (e.g. `Sandbox__Runtime=runsc`). There is no
   hand-copied `docker run` line that could drift. Each case is checked against `<case>/expected.json`: `verdicts`
   (any of), `messageContainsAny`, `maxSeconds`, plus "container removed". The script exits non-zero on any mismatch
   or leftover container. Format: `tests/hostile-submissions/README.md`.
4. **Cases** (each `tests/hostile-submissions/<case>/` has `Solution.cs` + `expected.json`) — the required set is
   enforced by `check-rules.ps1` SB-06: correct solution (Accepted), HTTP + raw socket (network errors), `while(true)`
   (Timeout), 2 GB (BudgetExceeded), thread bomb + process spawning (pids limit), writes to `/etc` and `/opt`
   (denied), exec from `/tmp` (noexec), forged result blocks (ignored). APIs outside the compile allow-list are
   reached **by reflection**: the container must stop them, not the compiler. Add grader-specific cases for other
   kinds.
5. **Run** (Git Bash / WSL / CI):
   ```bash
   ./scripts/test-sandbox.sh codebench-sandbox-<kind>:test tests/hostile-submissions
   ```
6. **Afterwards** confirm nothing is left running: `docker ps -a --filter ancestor=codebench-sandbox-<kind>:test`.

## Report

A table: case · expected · actual · pass/fail · notes (e.g. exit code, time). Any failure is a 🔴 SB
blocker — explain which control failed (network, limit, timeout, parsing) and the fix. Don't loosen a
flag or an expectation to make a case pass.
