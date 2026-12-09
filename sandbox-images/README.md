# sandbox-images

One image per grader kind, built in CI (`sandbox-images.yml`) and pulled by the sandbox daemon.
See [docs/guide/03-worker-and-sandbox.md](../docs/guide/03-worker-and-sandbox.md).

| File | Phase | Contents |
| --- | --- | --- |
| `algorithms.Dockerfile` | 2 ✅ | chiseled .NET 10 runtime (no shell, no package manager) + `src/Sandbox.Runner` published ReadyToRun; uid 10001, workdir `/tmp`, `ENTRYPOINT … --grader algorithms` |
| `database.Dockerfile` | 5 | algorithms image + PostgreSQL started inside the sandbox (data dir in `/tmp`) |
| `db-entrypoint.sh` | 5 | `initdb` into tmpfs, start postgres on a Unix socket, exec the runner |

Tests are **not** baked in: per [doc 09](../docs/guide/09-seed-data-and-admin.md), the worker pipes the
versioned problem bundle (from the NATS object store) into the sandbox together with the user code.

## Build and load (local)

The worker runs sandboxes on `sandbox-daemon` (Docker-in-Docker), never on the host daemon, so a local image must be
copied into it:

```powershell
powershell -File scripts/load-sandbox-image.ps1          # build + start sandbox-daemon + docker save | docker load
```

or by hand:

```powershell
docker build -f sandbox-images/algorithms.Dockerfile -t codebench-sandbox-algorithms:dev .
docker save codebench-sandbox-algorithms:dev | docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.dev.yml --env-file deploy/.env exec -T sandbox-daemon docker load
```

## How the image is meant to run

Started by the worker (2.9) with stdin attached and these flags (SB-01) — the image is verified under exactly them:

```
--network none --read-only --tmpfs /tmp:rw,nosuid,size=64m --cap-drop ALL --security-opt no-new-privileges
--pids-limit 64 --memory 256m --memory-swap 256m --cpus 1 --user 10001
```

- stdin: one `SandboxRunRequest` (bundle + code); stdout: the `RunnerProtocol` nonce line and one result block.
- `--grader algorithms` pins the kind: a bundle for another grader gets `InternalError` (reason on stderr).
- Environment: `DOTNET_TieredPGO=0` (steadier timings, guide 03), invariant globalization (same string behaviour
  everywhere), `DOTNET_EnableDiagnostics=0` (no debugger/profiler attach points), `HOME=/tmp`.
- The reference allow-list in the runner is not a boundary: reflection reaches any framework type. The container is
  the boundary — e.g. a reflected `TcpClient.Connect` fails with "Network is unreachable".
