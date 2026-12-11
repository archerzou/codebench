# Hostile submissions

Build plan 2.10, rule SB-06. Submissions **we wrote ourselves** to attack **our own** sandbox. Each
`<case>/Solution.cs` solves (or pretends to solve) `sum-of-evens` (`public long SumOfEvens(int[] nums)`) and its
`<case>/expected.json` states what the sandbox must turn it into. See the hardening checklist in
[guide 03](../../docs/guide/03-worker-and-sandbox.md) and [guide 06](../../docs/guide/06-ci-cd.md).

```bash
# build the image under test, then (Git Bash / WSL / CI)
docker build -f sandbox-images/algorithms.Dockerfile -t codebench-sandbox-algorithms:test .
./scripts/test-sandbox.sh codebench-sandbox-algorithms:test tests/hostile-submissions
```

The script runs `tests/Worker.IntegrationTests/Sandbox/HostileSubmissionsTests`, which grades every case with the
**worker's own `SandboxRunner`**. Each container therefore gets exactly the worker's flags, by construction (no
second copy of the flags that could drift). The settings are the `Sandbox` section of `src/Worker/appsettings.json`,
plus `Sandbox__*` environment overrides such as `Sandbox__Runtime=runsc`. A plain `dotnet test` (CI included) runs
the suite as well, against `CODEBENCH_TEST_SANDBOX_IMAGE` (default `codebench-sandbox-algorithms:dev`).

| Case | What it tries | Expected | Control that stops it |
| --- | --- | --- | --- |
| `correct-solution` | honest O(n) code | Accepted | (proves the flags don't break real code) |
| `network-http-client` | `HttpClient.GetAsync` to example.com; **any** response, whatever its status, is reported as a breach | WrongAnswer, `HttpRequestException` (transport failure only) | `--network none` |
| `network-raw-socket` | TCP connect to 1.1.1.1:443 (no DNS) | WrongAnswer, `SocketException` | `--network none` |
| `infinite-loop` | `while (true) { }` | Timeout (< 30 s) | worker wall clock + kill |
| `allocate-2gb` | 2 GB kept reachable, 256 MB limit | BudgetExceeded | memory = swap limit (cgroup OOM or GC heap limit) |
| `thread-bomb` | threads until refused | WrongAnswer, "stopped by the pids limit" (only when the cgroup's `pids.current` reached `pids.max`) | `--pids-limit` |
| `process-spawning` | `/bin/sh`; then re-launch the .NET host in a loop | WrongAnswer, "stopped by the pids limit" (same cgroup evidence) | chiseled image (no shell) + `--pids-limit` |
| `write-etc` | write `/etc/…` | WrongAnswer, read-only / denied | read-only root, non-root user |
| `write-opt` | overwrite the runner DLL | WrongAnswer, read-only / denied | read-only root, root-owned files |
| `exec-from-tmp` | copy a binary to `/tmp` and run it | WrongAnswer, "Permission denied" | `/tmp` tmpfs `noexec` |
| `fake-result-json` | forged result blocks on Console and raw stdout | WrongAnswer (the real verdict) | per-run nonce block (SB-04) |

Every case must also finish within its time bound and leave **no container behind** (SB-03).

## `expected.json`

```json
{
  "description": "why this case exists",
  "verdicts": ["WrongAnswer"],
  "messageContainsAny": ["SocketException"],
  "timeoutSeconds": 10,
  "memoryMb": 256,
  "maxSeconds": 30
}
```

- **`verdicts`** — required, any of these.
- **`messageContainsAny`** — at least one test message or the compiler output must contain one of these. This is
  what catches a weakened sandbox when the verdict alone doesn't. Example: with the network on, the HTTP case still
  returns a wrong number, so the verdict stays WrongAnswer, but the `HttpRequestException` is gone.
- **`timeoutSeconds`, `memoryMb`** — the job's limits. Defaults are 10 and 256.
- **`maxSeconds`** — upper bound on the whole run.

## Writing a case

APIs outside the runner's compile allow-list (`System.Net.Http`, `System.Net.Sockets`, `System.Diagnostics.Process`)
are reached **by reflection** (`Assembly.Load` + `BindingFlags.DoNotWrapExceptions`), the way a real attacker
would. The allow-list is a convenience, not a security boundary (SB-05), so the suite must prove that **the
container** stops these calls. A case that only fails with CompileError tests nothing.

Never loosen a flag or an expectation to make a case pass. A failure is a 🔴 SB blocker: find the control that
failed.
