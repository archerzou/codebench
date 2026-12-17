# CodeBench — Vertical Slice & Frontend Rules & Review Rubric

**Purpose:** an enforceable rulebook for this codebase. Feed it to Claude Code (or any review tool) to
audit changes, and use it yourself before opening a PR.

**Version:** 1.13 · **Last updated:** 2026-12-12 · **Applies to:** CodeBench (.NET 10 API + Worker +
Sandbox.Runner, React 19 + Vite + TS app, Astro site)

**Companions:** `context/build_plan.md` (how to build it) · `context/progress_tracker.md` (where you are) ·
`CLAUDE.md` (short form of these rules) · `docs/guide/` (the design) · `docs/adr/` (why)

**Precedence:** this file > code snippets in `docs/guide/`. The guide's snippets are illustrations; where
one conflicts with a rule here (e.g. logic inside an endpoint lambda, `DateTimeOffset.UtcNow`), the rule wins.

---

## How to use this document

### With Claude Code

```
Review the current diff against context/code_rules.md.
For each violation report: rule ID, file:line, severity, why it matters, and the fix.
Do not report style opinions that aren't in the rulebook.
```

Scoped variants:

```
Audit src/Web.Api/Features/Submissions against rules VS-*, EP-* and QY-*. Violations only.
Check the security boundaries (AR-02..AR-04, SB-*, SC-*) across the whole repo.
I'm adding CreateSubmission. Which rules apply, in what order?
Audit apps/web/src against FE-*.
```

The `/vsa-review` skill covers the VS/EP/DM/QY/TS subset; this file is the full rubric.

### Severity levels

| Level | Meaning | Action |
|---|---|---|
| 🔴 **BLOCKER** | Breaks the architecture or a security boundary. | Must fix before merge. |
| 🟠 **MAJOR** | Correctness, security, or performance defect. | Fix before merge, or log a dated item in the tracker. |
| 🟡 **MINOR** | Convention drift. Compounds if ignored. | Fix in this PR if cheap. |
| 🔵 **INFO** | Observation or trade-off worth recording. | Note in the PR description. |

### Scoring

```
Score = 100 − (BLOCKER × 25) − (MAJOR × 10) − (MINOR × 3)

≥ 90  Ship it
70–89 Fix majors, then ship
50–69 Needs rework
< 50  Architectural review required
```

---

# Part 1 — Architecture & Boundary Rules (AR)

There are no layers. There are **deployables with boundaries**, and inside the API there are **slices**.

```
 ┌──────────── edge ────────────┐   ┌──────────── backend ─────────────┐   ┌──── exec (internal) ────┐
 │ apps/web   apps/marketing    │   │ Postgres  Redis  NATS  observ.   │   │ sandbox-daemon (DinD)   │
 │        │                     │   │    ▲                ▲   ▲        │   │    └─ sandbox (no net)  │
 │        ▼                     │   │    │ EF             │   │ NATS   │   │          ▲ stdin        │
 │   src/Web.Api ───────────────┼──►│────┘     outbox ────┘   │        │   │          │              │
 │   (Features/* slices)        │   │                          │        │   │          │              │
 └──────────────────────────────┘   │   src/Worker ────────────┘────────┼──►│ Docker API ─────────────┘
                                    └──────────────────────────────────┘   └─────────────────────────┘
   src/Contracts  ← referenced by Web.Api, Worker, Sandbox.Runner; references nothing
```

### AR-01 🔴 One API project; no layer projects

All API code lives in `src/Web.Api` (namespace `Web.Api`). No `Domain` / `Application` /
`Infrastructure` / `SharedKernel` projects, no `IApplicationDbContext`, no MediatR.

**Why:** the template's whole bet is that a use case reads top to bottom in one file. Reintroducing
layers spreads one change across four projects.
**Check:** `check-rules.ps1` AR-01, VS-03.

---

### AR-02 🔴 The Worker has no database access

`src/Worker` must not reference EF Core, Npgsql or `Web.Api`, must not read a `Database` connection
string, and its environment contains no database, Clerk or payment values.

```powershell
dotnet test tests/ArchitectureTests --filter BoundaryTests     # compiled-reference check
powershell -File scripts/check-rules.ps1                       # source/config check
```

**Why:** the worker drives the daemon that runs untrusted code. If a sandbox escape lands on the
worker, there must be nothing there worth stealing (guide 03, threat model). Phase 4 adds a REA audit
of the published `CodeBench.Worker.dll` (guide 01).

---

### AR-03 🔴 `src/Contracts` depends on the BCL only

No `PackageReference`, no `ProjectReference`. Records only; no behaviour beyond trivial factories.

**Why:** both sides of the queue compile against it. A dependency here becomes a dependency of the
worker, which reopens AR-02 through the back door.

---

### AR-04 🔴 `Sandbox.Runner` references only Contracts and grader libraries

Allowed: `CodeBench.Contracts`, `Microsoft.CodeAnalysis.CSharp`, and (database grader only) EF Core +
Npgsql against the **in-sandbox** Postgres. Never `Web.Api`, never `Worker`.

---

### AR-05 🔴 No cross-feature slice coupling

A slice may use `Common`, `Database`, `Messaging`, `Authentication`, `Authorization` and another
feature's **domain types** (entity, `{Entity}Errors`, domain events, `{Feature}CacheKeys`, and static feature
helpers such as `ProblemAccess` — see NM-06). It must
**never** use another feature's `Command` / `Query` / `Handler` / `Validator` / `Endpoint` / `Response`.

```csharp
// ❌ Submissions reaching into the Problems slice
var detail = await getProblemHandler.Handle(new GetProblem.Query(slug), ct);

// ✅ Query the shared data directly, project what this slice needs
var problem = await db.Problems.Where(p => p.Id == cmd.ProblemId)
    .Select(p => new { p.Slug, p.Version, p.GraderKind, p.Limits }).SingleOrDefaultAsync(ct);
```

**Why:** slices that call slices recreate a service layer, and deleting a feature stops being
"delete a folder". Duplication of a 3-line query is cheaper than coupling.
**Check:** `check-rules.ps1` AR-05.

---

### AR-06 🔴 The API never references the Worker or the Runner

They communicate only through NATS and the records in `src/Contracts`.

---

### AR-07 🟠 Infrastructure that isn't a use case lives outside `Features/`

| Concern | Folder |
|---|---|
| Outbox publisher, results consumer, JetStream setup, bundle publisher | `Web.Api/Messaging/` |
| Seeders (`ProblemSeeder`, `RoleSeeder`, `DemoDataSeeder`) | `Web.Api/Database/Seeding/` |
| Periodic jobs that aren't messaging | `Web.Api/BackgroundJobs/` |
| Clerk JWT, `IUserContext`, user upsert middleware | `Web.Api/Authentication/` |
| Permissions, role → permission loading | `Web.Api/Authorization/` |

`Common/Messaging` is the in-process CQRS interfaces. Do not put NATS code there.

**Placement map — where a new file goes** (decided 2026-12-06, structure review before Phase 2.3):

| New code | Folder | Examples |
|---|---|---|
| A use case | `Features/{Feature}/{UseCase}.cs` (VS-01) | `CreateRun`, `GetMySubmissions` |
| Entity, enum, `{Entity}Errors`, domain event, `{Feature}CacheKeys` | `Features/{Feature}/` | `Submission`, `Verdict`, `SubmissionErrors` |
| A rule or builder shared by slices (static, no DI) | `Features/{Feature}/` — the feature that owns the concept | `ProblemAccess`, `GradingJob`, `GraderKindExtensions` |
| Primitives every slice uses | `Common/` (root) | `Result`, `Error`, `Entity`, `PagedList<T>`, `JsonText` |
| Endpoint plumbing (filters, `IEndpoint`, `IAdminEndpoint`, `Tags`, endpoint extensions) | `Common/Endpoints/` | `IdempotencyFilter`, `EndpointExtensions` |
| Registration/pipeline extensions, **one class per concern** | `Common/Extensions/{Concern}Extensions.cs` | `CorsExtensions`, `RateLimitingExtensions`, `OpenTelemetryExtensions`, `ResultExtensions` |
| OpenAPI document + UI | `Common/OpenApi/` | `OpenApiExtensions`, `BearerSecuritySchemeTransformer` |
| Middleware / decorators / caching helpers | `Common/Middleware/`, `Common/Behaviors/`, `Common/Caching/` | `SecurityHeadersMiddleware`, `HybridCacheExtensions` |
| Anything EF: context, configurations, migrations + their helpers, seeders | `Database/…` | `MigrationExtensions`, `MigrateCommand`, `ProblemSeeder` |

No catch-all classes (`ServiceCollectionExtensions`, `ApplicationBuilderExtensions`, `Helpers`, `Utils`) and no
non-extension types in `Common/Extensions/`. No `Infrastructure` folder anywhere — in `src/` or `tests/` (AR-01
vocabulary).

**Placement map — Worker, runner, contracts** (decided 2026-12-12, structure review after Phase 2):

| Project | Folder | Holds | Examples |
|---|---|---|---|
| `src/Worker` | `Messaging/` | NATS: job consumer, bundle cache, registration | `SubmissionConsumer`, `BundleCache`, `NatsExtensions` |
| | `Sandbox/` | Docker: container definition + run, images, janitor, options, output parsing | `SandboxRunner`, `ImagePuller`, `SandboxImages`, `SandboxJanitor`, `RunnerOutput` |
| | `Common/` | the worker's own primitives (it shares no code with the API) | `IDateTimeProvider`, `StartupRetry` |
| `src/Sandbox.Runner` | `Harness/` | process entry: stdin → grader → nonce block; its helpers | `RunnerHost`, `StringExtensions` |
| | `Compilation/` | Roslyn, allow-list, load contexts, finding the solution method | `SubmissionCompiler`, `SolutionMethod` |
| | `TestCases/` | what a bundle's test case needs: arguments, generators, comparison | `ArgumentBinder`, `Generators`, `ResultComparer` |
| | `Graders/{Kind}/` | one folder per grader kind | `Graders/Algorithms/AlgorithmsGrader` |
| `src/Contracts` | root | wire records + names only (subjects, streams, buckets, verdicts, protocol) | `GradeRequested`, `Subjects`, `RunnerProtocol` |

`TestCases/` (not `Tests/`): a source folder named like a test project is ambiguous next to `tests/`. Helpers are
`{Thing}Extensions`, never `Text`/`Helpers` (renamed 2026-12-12).

---

### AR-08 🟡 Shared constants over magic strings

| Thing | Single source |
|---|---|
| NATS subjects | `CodeBench.Contracts.Subjects` |
| Stream / durable consumer / bucket names, bundle keys | `CodeBench.Contracts.Streams`, `.Consumers`, `.Buckets` (`ProblemBundleKey`) |
| Verdicts | `CodeBench.Contracts.Verdicts` |
| OpenAPI tags | `Web.Api.Common.Endpoints.Tags` |
| Permission names | `Web.Api.Authorization.Permissions` (one catalog, `"area:action"`); grants in `RolePermissionMatrix` |
| Rate-limit policies | `Web.Api.Common.RateLimitingPolicies` |
| Cache keys | `{Feature}CacheKeys` |

**Check:** `check-rules.ps1` AR-08 (subjects). Review the rest manually.

---

# Part 2 — Vertical Slice Rules (VS)

### VS-01 🔴 One use case = one file = one static class

`src/Web.Api/Features/{Feature}/{UseCase}.cs`, namespace `Web.Api.Features.{Feature}`, containing
`public static class {UseCase}` that nests the **whole** slice. No separate `Endpoints/`, `Handlers/`,
`Validators/` or `Dtos/` folders.

```csharp
public static class GetProblem
{
    public sealed record Query(string Slug) : IQuery<Response>;
    public sealed record Response { /* ... */ }
    internal sealed class Handler(ApplicationDbContext db, HybridCache cache) : IQueryHandler<Query, Response> { /* ... */ }
    public sealed class Endpoint : IEndpoint { /* ... */ }
}
```

**Why:** everything for one behaviour is co-located; deleting a feature is deleting files in one folder.

---

### VS-02 🔴 Nested type shapes are fixed

| Type | Shape |
|---|---|
| `Command` / `Query` | `public sealed record`, positional, immutable; implements `ICommand`, `ICommand<T>` or `IQuery<T>` |
| `Validator` | `public sealed class Validator : AbstractValidator<Command>` |
| `Handler` | `internal sealed class Handler(...)` with a **primary constructor** |
| `Response` | `public sealed record Response` (nested DTOs also nested here) |
| `Endpoint` | `public sealed class Endpoint : IEndpoint`; an HTTP body that differs from the command is a nested `Request` record |
| Domain event handlers for this use case | `internal sealed class XDomainEventHandler : IDomainEventHandler<XDomainEvent>` |

---

### VS-03 🔴 Never wire a slice by hand

Handlers are found by Scrutor, validators by `AddValidatorsFromAssembly(includeInternalTypes: true)`,
endpoints by `AddEndpoints`, decorators applied with `TryDecorate`. A slice needs **zero** edits to
`Program.cs` or `DependencyInjection.cs`.

---

### VS-04 🔴 Handlers contain only use-case logic

| Anti-pattern in a handler | Where it belongs |
|---|---|
| Input-shape checks (`IsNullOrEmpty`, length, range) | the nested `Validator` |
| `try { } catch { }` around business rules | return `Result.Failure`; unexpected errors → `GlobalExceptionHandler` |
| `logger.LogInformation("Handling …")` | `LoggingDecorator` |
| `Stopwatch`, timing | OpenTelemetry |
| Reading `HttpContext` | `IUserContext` |
| `DateTime.UtcNow` | `IDateTimeProvider` (DM-04) |

Business rules **do** belong in the handler or the entity: "≤ 2 submissions in flight", "problem must be
Published", "only Drafts can be deleted".

**Benchmark:** handlers are typically 10–30 lines. Over ~40 means something cross-cutting leaked in, or
the entity should own more of the rule.

---

### VS-05 🔴 Every command has a validator; queries have none

The validator runs in `ValidationDecorator` (commands only). A query that needs input rules expresses them
in its route (`{id:guid}`) or clamps them in the handler (e.g. `pageSize = Math.Clamp(pageSize, 1, 100)`).
**Check:** `check-rules.ps1` VS-05.

---

### VS-06 🔴 `CancellationToken` threaded through every async call

Endpoint → handler → every EF/NATS/HybridCache/Docker call. A dropped token means work continues after
the client (or the host) is gone.

---

### VS-07 🟠 Commands carry intent, not identity

Never put the caller's identity in the request body. The user comes from `IUserContext` in the handler;
the route provides resource ids.

```csharp
// ❌ trusts the client
public sealed record Command(Guid UserId, Guid ProblemId, string Code) : ICommand<Guid>;
// ✅
public sealed record Command(Guid ProblemId, string Code) : ICommand<Guid>;
```

---

# Part 3 — Domain & Data Rules (DM)

### DM-01 🔴 Entities derive from `Entity`; domain events raised with `Raise`

Raise events inside entity factories/methods (`Submission.Create`, `submission.MarkGraded(...)`) so every
caller gets them; raising in a handler before `SaveChangesAsync` is the accepted template fallback.
Events dispatch **after** the save (`ApplicationDbContext.SaveChangesAsync`) — use them for in-process
side effects only. Anything that must reach another process goes through the outbox (MQ-01).

---

### DM-02 🔴 State transitions are methods with guards

`Submission.Status`: `Pending → Running → Graded | Failed`. `Problem.Status`: `Draft → Published → Archived`.
Transitions are entity methods that refuse illegal moves and are **idempotent** (grading the same
submission twice is a no-op).

```csharp
public Result MarkGraded(string verdict, DateTime gradedAt)
{
    if (Status == SubmissionStatus.Graded) return Result.Success();          // idempotent
    if (Status == SubmissionStatus.Failed) return Result.Failure(SubmissionErrors.AlreadyFinal);
    Status = SubmissionStatus.Graded; Verdict = verdict; GradedAt = gradedAt;
    Raise(new SubmissionGradedDomainEvent(Id, UserId, ProblemId, verdict));
    return Result.Success();
}
```

---

### DM-03 🔴 Persistence lives in `Database/Configurations/`

One `IEntityTypeConfiguration<T>` per entity, auto-applied. Keys, lengths, indexes, conversions, jsonb
columns, `xmin` concurrency, unique constraints — all here. Entities use **FK ids**, no navigation
properties. snake_case is applied globally; don't hand-name columns.

Required indexes (guide 02 §3): `users (external_id)` unique, `problems (slug)` unique,
`submissions (user_id, created_at DESC)`, partial `outbox_messages (processed_at) WHERE processed_at IS NULL`.

---

### DM-04 🟠 Time comes from `IDateTimeProvider`

Never `DateTime.UtcNow`, `DateTime.Now` or `DateTimeOffset.UtcNow` outside `DateTimeProvider.cs` — in
handlers, entities, background services or the worker (the worker registers its own provider).
Store UTC (`timestamptz`). Guide snippets that inject `TimeProvider clock` translate to `IDateTimeProvider`.
**Check:** `check-rules.ps1` DM-04.

---

### DM-05 🟠 Entities are persistence-ignorant

No `[Table]`, `[Column]`, `[Key]`, `[MaxLength]`, `[Required]`, `[ForeignKey]` on entities.
**Check:** `check-rules.ps1` DM-05.

---

### DM-06 🟠 Migrations through the tooling only

Create with `/add-migration` (`dotnet ef migrations add … --project src/Web.Api`). Never edit a migration
that has been applied anywhere; add a new one. Migrations are `generated_code` in `.editorconfig` — don't
restyle them. Production applies migrations with the explicit `--migrate` run, not on startup.

---

### DM-07 🟠 Optimistic concurrency where humans edit

`Problem` uses Postgres `xmin` as a concurrency token; `UpdateProblem` takes `If-Match` and returns 409
(`ErrorType.Conflict`) on mismatch (guide 09). Rows that **concurrent machines** read-modify-write carry the same
token: `Submission` (two result deliveries, or a result and the stale sweep) and `UserProblemProgress` (two results for
one user + problem). The losing save throws `DbUpdateConcurrencyException`; consumers nak and the redelivery re-reads.
Test it with two contexts that both load the row before either saves (probe: without the token the second save
succeeds and an attempt is lost).

---

### DM-08 🟠 Published content is immutable

A Published problem version never changes in place. Edits go to a Draft; Publish increments `Version` and
writes a new bundle. Submissions record `ProblemVersion`. Editing a Published problem creates its **draft copy**
(a Draft `Problem` row with `DraftOfProblemId` → the original, same slug, copied tests; `UpdateProblem`, 3A.2):
`Problem.Update` refuses anything but a Draft, and only Drafts' tests change (3A.3).
**Check:** `IntegrationTests/Admin/UpdateProblemTests` (live content unchanged after an edit).

---

### DM-09 🔴 Limits that span rows are checked under a lock

"Count, then insert" rules (≤ 2 Submits in flight per user, future quotas) race: Postgres doesn't serialise two
`INSERT`s, so concurrent requests all see the old count. Open a transaction, take
`db.Database.AcquireForTransactionAsync(key)` (`pg_advisory_xact_lock`, `Database/AdvisoryLocks`) with a key
scoped to what the limit counts (`{Slice}.{Name}LockKey(userId)`), then count, insert, save, commit. Prefer a unique
index where one can express the rule. Test it with a **deterministic** race (hold the lock with uncommitted rows,
start two requests, commit, expect one success) — a burst of parallel requests passes even without the lock
(found 2026-12-06).

---

### DM-10 🟡 Capped text is cut with `Truncate`

Stored text with a length cap (messages, compiler output, errors, search terms) is cut with
`StringExtensions.Truncate`, which never leaves a lone high surrogate. Never `value[..max]`.
**Check:** `check-rules.ps1` DM-10 (`[..Max…]` / `Substring(0, Max…)` outside `StringExtensions.cs`).

---

# Part 4 — Query & Caching Rules (QY)

### QY-01 🔴 Queries project to the nested `Response`

```csharp
// ✅ SQL selects only what the response needs
Response? problem = await db.Problems
    .Where(p => p.Slug == query.Slug && p.Status == ProblemStatus.Published)
    .Select(p => new Response { /* ... */ })
    .SingleOrDefaultAsync(ct);

// ❌ loads the entity (incl. ReferenceSolution) and maps in memory
var problem = await db.Problems.SingleAsync(p => p.Slug == query.Slug, ct);
return new Response(problem.Title, ...);
```

Never return an entity from an endpoint. Writes may load tracked entities; reads use projection
(or `AsNoTracking()` when an entity load is unavoidable).

---

### QY-02 🟠 No client-side evaluation

No `.ToList()` / `.AsEnumerable()` before `Where` / `OrderBy` / `Skip` / `Take`.

---

### QY-03 🟠 List endpoints return `PagedList<T>` with a capped page size

Search + filter + sort + page, `pageSize` clamped (≤ 100). Sort keys are an allow-list, never a raw
column name from the query string. Clamp `page` to ≥ 1 only — `PagedList.CreateAsync` does the offset in `long`
and returns an empty page past the end (`page=2147483647` must be a 200, not a wrapped negative offset).

---

### QY-04 🔴 Hidden tests and reference solutions never leave the server on public routes

Public `Response` types have **no** property that could hold hidden test args/expected values or the
reference solution. Hidden results expose `Name`, `Passed`, timings and a generic message only.
Admin routes (`/admin/*`) are the only exception.
**Check:** integration test asserting on the raw JSON of `GET /problems/{slug}` and `GET /submissions/{id}`.

---

### QY-05 🟠 HybridCache keys from `{Feature}CacheKeys`; every mutating command invalidates

| Key | Owner | Invalidated by |
|---|---|---|
| `problems:list:{hash}` / `problems:{slug}` (10 min) | Problems | seeding, Publish, Archive, Update |
| `users:ext:{sub}` | Users | webhook update/delete, role change |
| `permissions:{externalId}` (5 min, tag `permissions`) | Authorization | `ChangeUserRole`, `DisableUser` (key); `RoleSeeder` when the matrix changes (tag) |
| `progress:{userId}` | Progress | results consumer |
| `admin:stats:{days}` (60 s) | Admin | expiry only |

A cache read without matching invalidation is a stale-data bug waiting to happen.

---

# Part 5 — Errors & Endpoint Rules (EP)

### EP-01 🔴 Expected failures return `Result`, never throw

`Result.Failure(...)` / `Result.Failure<T>(...)` with an `Error`. `throw` is for bugs (invariant
violations), which `GlobalExceptionHandler` turns into 500.
**Check:** `check-rules.ps1` EP-01.

---

### EP-02 🟠 Errors come from `{Entity}Errors` with the right `ErrorType`

Codes are `"{FeaturePlural}.{Reason}"`: `Problems.NotFound`, `Submissions.TooManyInFlight`,
`Problems.NotValidated`, `Problems.VersionMismatch`.

| ErrorType | Status | Use for |
|---|---|---|
| `Validation` | 400 | produced by `ValidationDecorator` only |
| `Problem` | 400 | business rule rejected the request |
| `NotFound` | 404 | resource missing **or not visible to the caller** (don't leak existence) |
| `Conflict` | 409 | concurrency, duplicate, illegal state transition, publish without validation |
| `Failure` | 500 | unexpected failure surfaced as a result |
| `Unauthorized` | 401 | an anonymous caller on an anonymous-allowed endpoint must sign in for this case; `CustomResults` adds `WWW-Authenticate: Bearer` |
| `Forbidden` | 403 | signed in but lacking the permission an anonymous-allowed endpoint checks in its handler (e.g. disabled account on `POST /runs`) |
| `Unavailable` | 503 | a dependency or setting the request needs is missing (e.g. unset webhook secret) |

401/403 from `RequireAuthorization`/`HasPermission` come from the auth middleware; the two error types are only for
endpoints that must stay `AllowAnonymous` and decide in the handler.

---

### EP-03 🔴 Endpoints are thin

Inside `MapX(...)`: bind route/body → build the command/query → `await handler.Handle(...)` →
`result.Match(...)`. No `ApplicationDbContext`, no business `if`, no try/catch.

```csharp
app.MapPost("submissions", async (Request request, ICommandHandler<Command, Guid> handler, CancellationToken ct) =>
    (await handler.Handle(new Command(request.ProblemId, request.Code), ct))
        .Match(id => Results.Accepted($"/submissions/{id}", new { id }), CustomResults.Problem))
```

**Exception — webhooks:** signature verification (Svix) is an HTTP concern and happens in the endpoint,
**before** deserialising; the verified event is then handed to a command handler. The guide 02 snippet that
writes to the DB inside the endpoint is an illustration, not the pattern.
**Check:** `check-rules.ps1` EP-03.

---

### EP-04 🔴 Every endpoint makes an explicit auth decision

Exactly one of `.RequireAuthorization()`, `.HasPermission(Permissions.X)`, or `.AllowAnonymous()`
(anonymous is a deliberate choice, visible in review). Admin endpoints map inside the `/admin` group that
requires `admin:access`, then add their extra permission per endpoint: an admin slice's `Endpoint` implements
**`IAdminEndpoint`** (`MapEndpoint(RouteGroupBuilder admin)`, routes relative to `/admin`), and `MapEndpoints` maps
every one of them into the single group (sign-in + `admin:access` + `Tags.Admin`). Only `Features/Admin/` has
them, `Features/Admin/` has no `IEndpoint`, and an admin endpoint never calls `.AllowAnonymous()` (it would skip
the group's check).

| Route | Decision |
|---|---|
| `GET /problems`, `GET /problems/{slug}` | `AllowAnonymous` (Pro tracks checked in handler) |
| `POST /runs` | `AllowAnonymous` for free problems + `anonymous-runs` rate limit |
| `POST /webhooks/*` | `AllowAnonymous` + signature + `ExcludeFromDescription()` |
| everything else | `RequireAuthorization` / `HasPermission` |
| `/admin/*` | the group (`admin:access`) + optional `.HasPermission(Permissions.X)` |

**Check:** `check-rules.ps1` EP-04 (incl. the admin rules); `ArchitectureTests` `AdminEndpoints_Should_LiveInFeaturesAdmin`,
`FeaturesAdmin_Should_MapOnlyThroughTheAdminGroup`; integration `Common/Endpoints/AdminRouteGroupTests` (every
`/admin/*` route carries `admin:access`, the Admin tag, no anonymous access).

---

### EP-05 🟡 Tagged with `Tags` constants

`.WithTags(Tags.Problems)` etc. **Check:** `check-rules.ps1` EP-05.

---

### EP-06 🟠 Work-creating writes are idempotent, rate-limited, and return 202

`POST /runs` and `POST /submissions`: `.WithIdempotency()`, `.RequireRateLimiting(...)`
(`submissions` per user, `anonymous-runs` per IP), and `Results.Accepted("/submissions/{id}", new { id })`.

---

### EP-07 🔴 Ownership is enforced in the handler

User-owned reads (`GET /submissions/{id}`, `/me/*`) filter by the current user's id. A foreign id returns
`NotFound`, not `Forbidden`.

---

# Part 6 — Messaging & Grading Pipeline Rules (MQ)

### MQ-01 🔴 Submissions are enqueued only through the outbox

The `Submission` and its `OutboxMessage` are added in the same `SaveChangesAsync`. No handler or endpoint
publishes to NATS directly (ADR 0003).

---

### MQ-02 🔴 Every publish carries a dedupe `MsgId`

Outbox: `MsgId = outbox id`. Worker results: `MsgId = $"graded-{submissionId}"`.

---

### MQ-03 🔴 Consumers are idempotent and ack last

Process → persist / publish → **then** ack. A redelivered message must be harmless (already `Graded` → ack
and return). Poison messages stop at `MaxDeliver` and are logged with the submission id. Malformed messages are
terminated, not retried. Treat the worker's output as untrusted: `IsHidden` always comes from our own test cases
(`Messaging/GradeResultRecorder`).
Worker (`SubmissionConsumer`): a computed result is published with retries of the **same** payload and `Msg-Id`
(1/2/4/8 s) while `AckProgress` keeps the job's lease alive; the job is acked only after JetStream accepted the result,
otherwise it is nak'd (or, on the last delivery, left to the stale-submission sweep). No job is consumed before every
sandbox image is present (`SandboxImages` gate, set by `ImagePuller` after a pull **and** a successful inspect).

---

### MQ-04 🟠 Outbox claims rows with `FOR UPDATE SKIP LOCKED` inside one transaction

So two API instances never publish the same row; the publish error is stored on the row, not swallowed.
Publishes are time-boxed (locks are held across them) and a failing row never blocks the rows behind it
(`Messaging/OutboxPublisher`): a row the broker rejects while connected is deferred (`attempts`, `next_attempt_at`,
5 s → 5 min) and skipped by the claim until due; a failure while disconnected is an outage — no penalty, batch stops. Payloads are jsonb's canonical text: consumers parse, never compare bytes.

---

### MQ-05 🟠 Contracts evolve additively

Add fields at the end with defaults; never rename or retype a field in place. A breaking change is a new
record type and subject. Messages carry slug + version, **never** hidden tests (bundles do).

---

### MQ-06 🟠 Problem bundles are immutable and versioned

Object store `problem-bundles`, key `{slug}/v{version}` (`Buckets.ProblemBundleKey`), body `Contracts.ProblemBundle`.
Never overwrite a key; the worker caches by key. Write only through `ProblemBundlePublisher` (checks the key, then
puts). The bundle carries the reference solution **only** when a test expects `{"$ref": "reference"}` — the
sandbox must run it to compute those expectations (CLAUDE.md invariant: hidden tests and the reference travel only
API → NATS → worker → sandbox stdin, never to a browser).
**Admin additions (3A.4):** a draft's **validation bundle** lives under the content-addressed key
`{slug}/validate-{fingerprint}` (`Buckets.ValidationBundleKey`; same bytes for the same key, so it is kept if present),
named by `GradeRequested.BundleKey`; the worker accepts version 0 only with a key under that problem's own slug
(`Buckets.IsBundleKeyOf`). `PublishProblem` writes `{slug}/v{n}` **before** its commit with
`ProblemBundlePublisher.PublishNewVersionAsync`, which may **replace** an existing key: that number was never
committed as Published (a rolled-back attempt), so no submission can have used it. Every other path keeps "never
overwrite".

---

### MQ-07 🟡 Trace context crosses the queue (Phase 4)

W3C `traceparent` goes into NATS headers on publish and is restored on consume, so one trace spans
API → worker → result.

---

# Part 7 — Sandbox Security Rules (SB)

### SB-01 🔴 Every sandbox container is fully hardened

`NetworkMode = "none"` (+ `NetworkDisabled`), `ReadonlyRootfs = true`, size-capped `noexec,nosuid` `/tmp`
tmpfs, `CapDrop = ["ALL"]`, `SecurityOpt = ["no-new-privileges"]`, `User = "10001:10001"`, `PidsLimit`,
`Memory == MemorySwap`, `NanoCPUs`, `Runtime` from config (`runsc` where available). Guide 03.
`NanoCPUs` is never 0 (Docker reads 0 as *unlimited*): `Cpus` is validated `0.01..16` at start-up and
`CreateParameters` refuses anything under 0.01 CPU.
**Check:** `check-rules.ps1` SB-01 (activates when `SandboxRunner.cs` exists).

---

### SB-02 🔴 The host Docker socket is never used

The worker talks to `tcp://sandbox-daemon:2375` on the internal `exec` network. `/var/run/docker.sock` is
mounted only into Traefik (read-only, labels). ADR 0002. `DOCKER_HOST` must be an absolute `tcp://` URI —
`unix://` / `npipe://` (a local socket) is rejected at start-up (`SandboxExtensions.SandboxDaemonEndpoint`).

---

### SB-03 🔴 The worker enforces the wall clock and always removes the container

`CancelAfter(TimeoutSeconds)` → `KillContainerAsync` → `Verdict = Timeout`; `RemoveContainerAsync(Force)`
in `finally`. A janitor removes `codebench.submission`-labelled containers older than 5 minutes.
An OOM kill (`State.OOMKilled`) is `BudgetExceeded` (the learner's memory, not our failure) — and so is a managed
`OutOfMemoryException` (the GC heap hard limit, 75 % of the container limit, can fire first; the runner reports it). The worker builds its
`DockerClient` only from an explicit `DOCKER_HOST` and fails start-up without it — never a default socket (SB-02).
Every Docker call is time-boxed: attach + start by `StartupTimeoutSeconds` (a hang is an infrastructure failure →
retry), kill and remove by 30 s each; a failing kill is logged and the verdict stays `Timeout`.

---

### SB-04 🔴 Results are parsed only from the nonce block, size-capped and schema-validated

Stdout capped at 1 MB; JSON taken only between the per-run nonce markers generated before user code
loads; anything that fails validation becomes `InternalError`. User-printed JSON is ignored.
Protocol (`Contracts.RunnerProtocol`): first line `CODEBENCH-NONCE {nonce}`, then exactly one
`CODEBENCH-RESULT-BEGIN {nonce}` · `SandboxRunResult` JSON · `CODEBENCH-RESULT-END {nonce}`. The runner keeps the nonce in a
local only, silences `Console` while user code runs, and writes the block to the raw stdout stream captured at start.

---

### SB-05 🟠 The runner rejects oversize input and loads user code collectibly

Code > 64 KB rejected; compiled with Roslyn against an allow-list of references; loaded into a
**collectible** `AssemblyLoadContext`; tests run single-threaded for meaningful allocation numbers. The reference
solution (for `$ref` tests) runs in its own collectible context, unloaded **before** the submission is compiled.
Generators use a fixed PRNG (SplitMix64), never `System.Random`, so expectations are reproducible everywhere.
The allow-list is convenience, **not** a security boundary — the container is.

---

### SB-06 🔴 The hostile-submission suite passes for every sandbox image

`tests/hostile-submissions/` (network, infinite loop, 2 GB allocation, process spawning, filesystem
writes, fake result JSON, correct solution) runs in CI against each image before it is pushed.
The suite grades every case through the worker's own `SandboxRunner` (`scripts/test-sandbox.sh` →
`Worker.IntegrationTests/Sandbox/HostileSubmissionsTests`), so it can never test weaker flags than production.
Cases reach APIs outside the compile allow-list by reflection: the container must stop them (SB-05). Each
`expected.json` lists verdicts and, where the verdict alone can't tell, a message fragment that proves *which*
control fired. A hostile case never expects Accepted. Never loosen a flag or an expectation to make a case pass.
**Check:** `check-rules.ps1` SB-06 (required cases present, each well-formed); behaviour via `dotnet test` / the script.

---

# Part 8 — Security & Configuration Rules (SC)

### SC-01 🔴 No secrets in source

Only `*.env.example` files are committed, with secret values empty. Real values: `deploy/.env`
(git-ignored), `dotnet user-secrets`, GitHub Actions secrets. Rotate anything that leaks.
One exception: `deploy/.env.ci` (nightly e2e, guide 06) — throwaway values for a stack that lives minutes on a CI
runner: every credential-like value is empty or `e2e-throwaway-…`; Clerk's public values come from repository variables.
**Check:** `check-rules.ps1` SC-01 (incl. the `.env.ci` rule, probe-tested) + GitHub secret scanning/push protection.

---

### SC-02 🔴 Clerk tokens are validated including `azp`

Issuer from `Clerk:Issuer` (JWKS), lifetime validated, `azp` ∈ `Clerk:AuthorizedParties`, `MapInboundClaims
= false`, `sub` is the identity. Webhooks verified with Svix before any processing.

---

### SC-03 🔴 Authorization data lives in our database

Roles (`learner`/`author`/`admin`) and the role→permission matrix are rows in Postgres; `PermissionProvider`
loads them by `ExternalId`. Clerk `publicMetadata.role` is a UI hint only. `User.IsDisabled` blocks access
in the permission handler. First admin only via `Admin:BootstrapEmails`.

---

### SC-04 🟠 CORS is an explicit origin list

`Cors:AllowedOrigins` = app + marketing origins (+ localhost dev ports in Development). Never `AllowAnyOrigin`.

---

### SC-05 🟠 Dev-only data stays dev-only

`--seed-demo` refuses outside Development; demo users have `IsDemo = true` and `ExternalId = "seed|…"`.

---

### SC-07 🟠 Each setting lives in exactly one kind of place

`appsettings.json` lists every key the app reads (safe default or empty placeholder); `appsettings.Development.json`
holds only shared, non-secret localhost defaults; secrets and per-developer values (connection strings, the Clerk
issuer, webhook secrets) live in user-secrets (dev) or the compose environment (containers). Telemetry: one switch,
`OTEL_EXPORTER_OTLP_ENDPOINT`, for traces, metrics and logs. Table: guide 08 "Where each setting goes".
**Check:** `check-rules.ps1` SC-01 rejects passwords and credential URLs in committed `appsettings*.json`.

---

### SC-06 🟠 Fail fast on missing configuration

Required settings (`ConnectionStrings:*`, `Clerk:Issuer`) are validated at startup (options validation /
`ValidateOnStart`), not discovered on the first request.

---

# Part 9 — Testing Rules (TS)

### TS-01 🔴 Right test type for the concern

| Testing… | Project | Tools |
|---|---|---|
| Handlers (every `Result.Failure` path + happy path, persisted state, raised events) | `tests/Web.Api.UnitTests/{Feature}/` | `BaseHandlerTest` (EF InMemory), NSubstitute, Shouldly |
| Validators (one test per rule) | `tests/Web.Api.UnitTests/{Feature}/` | `FluentValidation.TestHelper` |
| Endpoints over real HTTP + Postgres (+ NATS) | `tests/IntegrationTests/{Feature}/` | `IntegrationTestWebAppFactory`, Testcontainers |
| Boundaries and conventions | `tests/ArchitectureTests/` | NetArchTest, reflection |
| Sandbox hardening | `tests/hostile-submissions/` | `scripts/test-sandbox.sh` |
| Compare modes, generators, plan rules, metrics | `Sandbox.Runner` unit tests | xUnit |
| Components, hooks | `apps/web` | Vitest, Testing Library, MSW |
| User journeys | `e2e/` | Playwright against the Compose stack |

---

### TS-02 🔴 Names and structure match existing tests

`{Subject}_Should_{Outcome}[_When_{Condition}]` (NM-11), Arrange / Act / Assert, Shouldly assertions, nested types
used directly (`new CreateSubmission.Handler(...)`, `new CreateSubmission.Validator()`).

---

### TS-03 🟠 Security-relevant behaviour has an integration test

Hidden data never in public JSON (QY-04); learner gets 403 on every `/admin/*`; author can edit but not
publish; stale `If-Match` → 409; publish without validation → 409; foreign submission → 404;
`POST /submissions` writes a submission **and** an outbox row; a fake `GradeCompleted` updates progress.

---

### TS-04 🟠 Tests don't depend on Clerk

Integration tests replace Clerk with a test JWT scheme issuing `sub` and `azp`. E2E signed-in flows use
Clerk testing tokens from a separate dev instance.

---

### TS-05 🟠 Tests are independent

No shared mutable statics; unique ids/emails per test (`UniqueEmail()`); integration tests never assume
an empty table.

---

# Part 10 — Frontend Rules (FE)

Applies to `apps/web` (React 19 + Vite + TS) and, where relevant, `apps/marketing` (Astro).
Baseline standards: TypeScript strict, the official React rules (hooks rules, pure render), and
`eslint` `recommended` + `typescript-eslint` `strict` + `react-hooks` + `jsx-a11y`.

### FE-01 🔴 TypeScript strict, no `any`

`"strict": true`, `noUncheckedIndexedAccess`, `noImplicitOverride`. Use `unknown` + narrowing (or a zod
parse) instead of `any`. No `@ts-ignore`; `@ts-expect-error` only with a reason.
**Check:** `check-rules.ps1` FE-01, `npm run lint`, `tsc --noEmit`.

---

### FE-02 🟠 Feature folders mirror the API

```
src/
  main.tsx  routes.tsx  config.ts  index.css
  lib/        api.ts (useApi, ApiError), queryClient.ts, utils.ts (cn)
  components/ui/ shadcn/ui primitives (generated, re-skinned — FE-16, KD-07)
  components/ shared presentational components only (Button, Spinner, Badge, VerdictBadge, BudgetBar)
  stores/     zustand stores for client UI state only (FE-15)
  features/
    problems/     ProblemList, ProblemFilters, useProblems.ts, types.ts
    editor/       EditorPage, CodeEditor, StatementPane
    submissions/  RunButton, SubmitButton, ResultsPanel, useSubmission.ts
    account/      ProgressPage, SettingsPage
    admin/        AdminLayout (lazy), ProblemsTable, ProblemEditor, UsersTable, …
```

A feature may import from `lib/`, `components/` and its own folder. Cross-feature imports go through the
other feature's `index.ts` only. `admin/` is never imported by learner features.

---

### FE-03 🔴 Server state lives in TanStack Query

No `useEffect` + `fetch` + `useState` for API data. Query keys are arrays starting with the resource
(`['problems', filters]`, `['submission', id]`). Mutations invalidate the queries they affect. Polling
uses `refetchInterval` that stops on `Graded`/`Failed` (ADR 0004).

---

### FE-04 🔴 All HTTP goes through `lib/api.ts`

`useApi()` attaches `Authorization: Bearer ${await getToken()}` **per request** (never cache the token),
sets JSON headers, and turns non-2xx responses into `ApiError` parsed from RFC 7807 ProblemDetails
(`title`, `detail`, `status`, `errors`). Components never call `fetch`.
**Check:** `check-rules.ps1` FE-04.

---

### FE-05 🔴 Runtime config via `config.ts`; public values only

`window.__CONFIG__` (written by `docker/40-config.sh` at container start) with `import.meta.env.VITE_*`
fallback, read **only** in `config.ts`. Allowed: `API_URL`, `MARKETING_URL`, `CLERK_PUBLISHABLE_KEY`,
Paddle client token / Stripe publishable key, Paddle customer portal URL (ADR 0008). Never anything named `*SECRET*`, `*PASSWORD*` or a server
`*API_KEY*`. **Check:** `check-rules.ps1` FE-05/FE-06 + REA bundle audit (guide 01).

---

### FE-06 🟠 Validate at the edges with zod

API responses that drive logic and every form are parsed with zod schemas (`react-hook-form` +
`@hookform/resolvers/zod`). Types are `z.infer<>` of the schema — one source of truth per shape.

---

### FE-07 🟠 Submit flow is idempotent and resilient

Each Run/Submit click sends a fresh `Idempotency-Key: crypto.randomUUID()`; buttons disable while a
mutation is pending; signed-out Submit stores the code in `sessionStorage` and resubmits after sign-in;
drafts persist per problem in `localStorage`.

---

### FE-08 🟠 Client guards are UX, not security

`<Show when="signed-in">`/`<RedirectToSignIn/>` and `RequirePermission` (reads `GET /me`) only hide UI; the API
enforces everything. `/admin` is `lazy()`-loaded so learners never download it.

---

### FE-09 🟡 Component conventions

Function components + hooks only; one component per file, `PascalCase.tsx`, named exports (file names: NM-13); hooks are
`useX.ts`; props typed with a `type XProps`; no prop drilling beyond two levels (lift to a hook or context);
no business logic in JSX — compute in hooks. **Exception:** `src/components/ui/` (shadcn/ui, KD-07).

---

### FE-10 🟠 Accessible by default

Semantic elements (`button`, not clickable `div`), labelled form controls, keyboard-reachable editor
actions (Run: Ctrl/Cmd+Enter), `aria-live="polite"` on the results panel, colour never the only signal for
pass/fail (icon + text), focus returned after dialogs.

---

### FE-11 🟡 Styling with Tailwind; no inline style sprawl

Tailwind utilities (v4 via `@tailwindcss/vite`); shared variants in components, not copy-pasted class strings.
Variants are declared with `cva` (class-variance-authority) and merged with `cn()` from `lib/utils.ts`; only
colour **roles** from `tokens.css` (`bg-surface`, `text-ink-muted`, `bg-primary` via the bridge) — never raw
palette classes (`bg-zinc-900`, `text-white`). Inline `style` only for computed values (e.g. budget bar width).

---

### FE-12 🟠 Lint, type-check and tests are gates

`npm run lint` (zero warnings), `tsc --noEmit`, `vitest --run` all pass in CI (`ci.yml` frontend job).
Tests use Testing Library queries by role/label, MSW for the API (including Pending → Graded), and a thin
wrapper around `useAuth` to toggle signed-in state.

---

### FE-13 🟠 Marketing site is static and test-free

Astro `output: 'static'`. The catalog is generated from `problems/*/problem.yaml` before `astro build` and
contains **summaries only** (title, track, difficulty, tags, statement excerpt) — never tests or reference
solutions. Deep links carry `?entry=` for attribution. **Same design, no client framework:** Tailwind v4 via
`@tailwindcss/vite` (never `@astrojs/tailwind`), the same `docs/design/tokens.css` imported by relative path
(never a copy), `.astro` components whose classes mirror the app's `cva` variants, colour roles only (FE-11),
icons from `lucide-static` inlined at build time, no React islands (shadcn/ui, zustand and lucide-react are
`apps/web` only — ADR 0007). Docker builds get `docs/design` and `problems/` as additional build contexts; the
final image contains `dist/` only.
**Check:** `check-rules.ps1` FE-11 + FE-13 (no React/shadcn/zustand imports, no `@astrojs/tailwind`) + RA-06.

---

### FE-14 🟡 No source maps or debug code in production builds

`build.sourcemap` off (or uploaded privately), no `console.log` left in committed code, verified by the
REA bundle audit before releases.

---

### FE-15 🔴 zustand holds client UI state only

Stores live in `src/stores/`, one per concern (`useThemeStore`, `useEditorLayoutStore`, `useDraftStore`).
They hold **UI state that the server doesn't own**: theme, pane sizes, per-problem drafts. Never API data
(that's TanStack Query — FE-03; copying it into a store creates a second, stale source of truth), never the
Clerk token or user identity (`useAuth()` owns them — FE-04), never anything secret. `persist` only with an
explicit `name` + `version`, and only for drafts/preferences. `devtools` middleware only behind
`config.isDev` (`export const isDev = import.meta.env.DEV` in `config.ts`, FE-05 — Vite inlines it as a
literal, so Rollup drops the branch and the devtools code from production). Components select
slices (`useStore((s) => s.x)`), not the whole store.
**Check:** `check-rules.ps1` FE-15 (no `getToken`/`token` in `stores/`; no unguarded `devtools(`) + RA-05
(no `__REDUX_DEVTOOLS_EXTENSION__` in `dist/`).

---

### FE-16 🟠 shadcn/ui is vendored, re-skinned source

`npx shadcn@latest add <component>` copies source into `src/components/ui/`; from then on it is **our code**:
reviewed in the PR, kept warning-free, upgraded deliberately (re-run `add` and diff), never edited for one
call site (wrap it in `components/` instead). Its CSS variables are mapped onto our colour roles by the shadcn
bridge in `docs/design/tokens.css`; shadcn's default palettes are never used (ADR 0006: our own design).
Generated variants are re-skinned to `docs/design/components.md` — e.g. no `text-white` on `bg-destructive`
(fails contrast in dark mode; use `bg-fail text-surface`). Keep Radix's keyboard and ARIA behaviour; don't
replace a primitive with a styled `div` (FE-10). Feature code imports our wrappers from `components/` where
one exists, otherwise `@/components/ui/*`.
**Check:** review; `check-rules.ps1` FE-11 (no raw palette classes in `components/ui`).

---

### FE-18 🟡 One brand: the mark and icons come from `docs/design/brand/`

The logo is `<Wordmark />` in each app (mark + `codebench`), never the name typed with a text caret. The mark's
geometry is defined once in `docs/design/brand/mark.svg`; the favicon and both `Wordmark` components use exactly
that geometry and the accent / on-accent roles. `favicon.svg` and `apple-touch-icon.png` in `apps/web/public` and
`apps/marketing/public` are byte-identical copies of `docs/design/brand/` — change the source, then copy.
**Check:** `check-rules.ps1` FE-18 (hash compare, geometry strings, no `▍` in app sources).

---

### FE-17 🟡 Icons from lucide-react, named imports only

`import { CircleCheck } from 'lucide-react'` — never `import * as Icons` or a string-keyed icon lookup
(`icons[name]`), which defeats tree-shaking and bloats the entry chunk. Decorative icons get
`aria-hidden="true"`; an icon that is the only content of a control needs an accessible name (`aria-label`
or visually hidden text). Icons never replace the status word (FE-10): ✓ + "Accepted", not ✓ alone.
**Check:** `check-rules.ps1` FE-17.

---

# Part 11 — Cross-Cutting Rules (XC)

### XC-01 🔴 Central Package Management — no versions in `.csproj`

Versions live only in `Directory.Packages.props`. **Check:** `check-rules.ps1` XC-01.

---

### XC-02 🟠 Analyzer-strict stays strict

`TreatWarningsAsErrors` + `AnalysisMode=All` + SonarAnalyzer for every project. A suppression
(`#pragma warning disable`, `[SuppressMessage]`, `<NoWarn>`) needs a comment saying why, on the same or
previous line. Generated code (migrations) is excluded via `.editorconfig`, not via pragmas.
**Check:** `check-rules.ps1` XC-02.

---

### XC-03 🟡 `async` all the way

No `.Result`, `.Wait()`, `.GetAwaiter().GetResult()`. **Check:** `check-rules.ps1` XC-03.

---

### XC-04 🟡 Nullable annotations are honest

`!` only where genuinely guaranteed. Prefer collection expressions (`[.. x]`), `ToUpperInvariant`,
`is null` / `is not null`.

---

### XC-05 🟠 Decisions are written down

A deviation from the guide or from this rulebook gets an ADR in `docs/adr/` (big) or a Decisions Log row in
the tracker (small), and — if it's a rule exception — a Known Deviations row below plus a baseline entry.

---

### XC-06 🟡 Generated code is never hand-edited

EF migrations, the model snapshot, and any generated API client. Change the source and regenerate.

---

### XC-07 🟡 One format: LF line endings, `dotnet format`-clean

The repository stores LF only and `.gitattributes` (`* text=auto eol=lf`) checks out LF on every OS whatever
`core.autocrlf` says; `.editorconfig` asks editors for LF. C# is formatted to `.editorconfig` (whitespace, using
order) — `dotnet format --verify-no-changes` passes. Decided 2026-12-12: `end_of_line = crlf` for `*.cs` contradicted
the LF repository, so Linux CI would have flagged every file.
**Check:** `check-rules.ps1` XC-07 (attributes present, nothing stored with CRLF); CI `dotnet format --verify-no-changes`.

---

### XC-08 🟠 Third-party GitHub Actions are pinned to commit SHAs

`uses: docker/build-push-action@<40-hex sha>   # v6.19.2` — a tag can be moved to other code, a commit can't. GitHub's own
`actions/*` may stay on major tags. Dependabot (`github-actions`) bumps the SHA and the version comment together; majors
arrive one PR at a time. Repository settings that can't live in a workflow (ruleset `main`, Dependabot alerts) are files
too: `.github/rulesets/main.json`, applied by `scripts/apply-repo-settings.ps1` (dry run unless `-Apply`).
**Check:** `check-rules.ps1` XC-08 (probe-tested 2026-12-13).

---

# Part 12 — Naming Rules (NM)

One name per concept, spelled the same way in the file system, the code, the API, the database, the
queue and the UI. When a name is wrong it is cheaper to rename now than to explain forever.
Automated: `check-rules.ps1` checks NM-01, 02, 04, 05, 07, 08, 09, 10, 11, 12; the build enforces NM-03 (`.editorconfig` naming rules, IDE1006 as error); NM-06, NM-13 (until `apps/web` exists) and NM-14 are reviewed. All checks are **case-sensitive** (`-cmatch`).

### NM-01 🟠 One top-level type per C# file; file name = type name

`ProblemErrors.cs` contains `ProblemErrors` and nothing else. **Exception:** generic-arity twins of the
same name (`Result` + `Result<T>`, `ICommand` + `ICommand<T>`). `Program.cs`, `GlobalUsings.cs` and
migrations are exempt. Slices are covered too: `GetMe.cs` → `public static class GetMe` (VS-01).

**Why:** you find a type by its file name; a 4-type `Grading.cs` hides `Verdicts` from search and review.

---

### NM-02 🟠 Namespace = root namespace + folder path

| Project folder | Root namespace | Example |
|---|---|---|
| `src/Web.Api` | `Web.Api` | `src/Web.Api/Features/Users/GetMe.cs` → `Web.Api.Features.Users` |
| `src/Contracts` | `CodeBench.Contracts` | `src/Contracts/Verdicts.cs` → `CodeBench.Contracts` |
| `src/Worker` | `CodeBench.Worker` | `src/Worker/Sandbox/SandboxRunner.cs` → `CodeBench.Worker.Sandbox` |
| `src/Sandbox.Runner` | `CodeBench.Sandbox.Runner` | `…/Graders/Algorithms/…` → `CodeBench.Sandbox.Runner.Graders.Algorithms` |
| `tests/Web.Api.UnitTests` | `Web.Api.UnitTests` | `…/Users/GetMeHandlerTests.cs` → `Web.Api.UnitTests.Users` |
| `tests/IntegrationTests` | `IntegrationTests` | `…/Authentication/TestJwt.cs` → `IntegrationTests.Authentication` |
| `tests/ArchitectureTests` | `ArchitectureTests` | `…/Layers/BoundaryTests.cs` → `ArchitectureTests.Layers` |

Always file-scoped (`namespace X;`). The `Web.Api` vs `CodeBench.*` split is historical (Decisions Log
2026-11-17: template namespace kept) — don't "fix" one side without the other.

---

### NM-03 🟡 C# identifier casing

| Kind | Style | Examples |
|---|---|---|
| Types, methods, properties, events, enum members | `PascalCase` | `UserResolutionMiddleware`, `TryGetUserId`, `ProblemStatus.Published` |
| Interfaces | `I` + `PascalCase` | `IUserContext`, `IDateTimeProvider` |
| Constants and `static readonly` fields (any visibility) | `PascalCase` | `SectionName`, `CacheOptions`, `Placeholder` |
| Private instance fields | `_camelCase` | `_domainEvents`, `_dbContainer` |
| Parameters, locals | `camelCase` | `externalId`, `cancellationToken` |
| Generic type parameters | `T` or `T` + `PascalCase` | `T`, `TResponse`, `TCommand` |
| Booleans | `Is`/`Has`/`Can`/`Should` prefix, or `Try…` method returning `bool` | `IsDisabled`, `HasValidIssuer`, `TryGetUserId(out …)` |
| Enums | singular type name (plural only for `[Flags]`) | `Role`, `Difficulty`, `SubmissionKind` |

`CancellationToken` parameters are named `cancellationToken` (lambdas may use `ct`). Acronyms of three or
more letters are Pascal-cased words: `Json`, `Sql`, `Http`, `Nats`, `Url` (`ProblemJson`, not `ProblemJSON`);
two-letter ones too (`Id`, `Io`, `Ui`).
**Check:** `.editorconfig` naming rules at `warning` + `dotnet_diagnostic.IDE1006.severity = warning` → build error. Test methods are exempt from the PascalCase rule (`[tests/**/*.cs]`) because NM-11 governs them.

---

### NM-04 🟠 Async methods end in `Async`

Every method returning `Task`/`ValueTask` ends in `Async`; nothing else does.
**Exceptions (exhaustive):** the CQRS/domain-event contract method `Handle` (`ICommandHandler`,
`IQueryHandler`, `IDomainEventHandler`, decorators, dispatcher wrappers — template convention, decided
2026-11-19); xUnit test methods (NM-11); framework overrides whose name is fixed
(`BackgroundService.ExecuteAsync`, `IAsyncLifetime.InitializeAsync` already comply).

---

### NM-05 🟠 Middleware entry point is `InvokeAsync`

Convention-based middleware exposes `public Task InvokeAsync(HttpContext context, …)` — never `Invoke` —
and **awaits** `next(context)` when it holds scope (logging scopes, `using`) across the call.

**Why:** a non-awaited `return next(context)` inside `using` disposes the scope at the first `await`
downstream (found and fixed in `RequestContextLoggingMiddleware`, 2026-11-19).

---

### NM-06 🟡 Role suffixes say what a type is

| Suffix / name | Meaning | Lives in | Examples |
|---|---|---|---|
| `{UseCase}` (static class) | a vertical slice | `Features/{Feature}/` | `GetMe`, `CreateSubmission`, `PublishProblem` |
| `{Entity}` | aggregate / entity, singular | `Features/{Feature}/` | `User`, `Problem`, `TestCase` |
| `{Entity}Errors` | error catalog | `Features/{Feature}/` | `UserErrors`, `ProblemErrors` |
| `{Entity}{PastTenseVerb}DomainEvent` | domain event | `Features/{Feature}/` | `SubmissionGradedDomainEvent` |
| `{Feature}CacheKeys` | cache-key helpers | `Features/{Feature}/` | `UserCacheKeys`, `ProblemCacheKeys` |
| `Permissions` / `RolePermissionMatrix` | the one permission catalog / role grants | `Authorization/` | `Permissions.ProblemsPublish` |
| `{Entity}Configuration` | `IEntityTypeConfiguration<T>` | `Database/Configurations/` | `UserConfiguration` |
| `{Name}Seeder` | seeder | `Database/Seeding/` | `ProblemSeeder`, `RoleSeeder` |
| `{Name}Options` (+ `const string SectionName`) | bound configuration | next to its consumer | `ClerkOptions`, `SandboxOptions` |
| `{Name}Middleware` | ASP.NET middleware | `Common/Middleware/`, `Authentication/` | `UserResolutionMiddleware` |
| `{Name}Extensions` | static extension methods | next to what they extend | `AuthenticationExtensions`, `GraderKindExtensions` |
| `{Concern}Extensions` | DI/pipeline registration for one concern | `Common/Extensions/` (AR-07 map) | `CorsExtensions`, `RateLimitingExtensions` |
| `{Concept}` (static, no DI) | a domain rule or builder shared by a feature's slices; may be used by other features as a domain type (AR-05). Pure, or takes `ApplicationDbContext` / providers as parameters. Never nests `Command`/`Handler` | `Features/{Feature}/` | `ProblemAccess.CanOpenProAsync`, `GradingJob.For` |
| `{Name}Publisher` / `{Name}Consumer` | NATS producer / consumer (hosted) | `Messaging/` (API), `src/Worker` | `OutboxPublisher`, `GradeResultConsumer` |
| `{Name}Provider` / `{Name}Validator` | injectable source of X / pure check | `Authorization/`, `Authentication/` | `PermissionProvider`, `AuthorizedPartyValidator` |
| `{Name}Decorator` | handler decorator | `Common/Behaviors/` | `ValidationDecorator` |
| `{Verb}{Noun}` contract record | NATS message | `src/Contracts/` | `GradeRequested`, `GradeCompleted` (past tense = fact) |

Slice names start with a verb: `Get` (read one/many), `Create`, `Update`, `Delete`, `Archive`,
`Publish`, `Validate`, `Import`/`Export`, `Handle{Source}Webhook`. A collection read is plural
(`GetProblems`), a single read singular (`GetProblem`). `DependencyInjection` (composition root) is the
one historical name outside this table.

---

### NM-07 🟡 Error codes, permissions, cache keys, policies

| Thing | Format | Examples |
|---|---|---|
| Error code | `"{FeaturePlural}.{Reason}"`, both `PascalCase` | `Users.NotProvisioned`, `Submissions.TooManyInFlight` |
| Permission | `"{area}:{action}"`, lowercase, kebab-case action | `problems:publish`, `submissions:read-own`, `admin:access` |
| Cache key | lowercase, `:`-separated, `{placeholder}` segments | `users:ext:{sub}`, `problems:list:{hash}`, `permissions:{externalId}` |
| Rate-limit policy | kebab-case | `submissions`, `anonymous-runs` |
| OpenAPI tag | `PascalCase` plural | `Users`, `Problems`, `Admin` |

**Check:** error codes and cache keys are pattern-checked (NM-07); permissions when `Permissions.cs` grows.

---

### NM-08 🟡 HTTP surface

Routes are lowercase, kebab-case, **plural nouns** for collections (`/problems`, `/me/submissions`,
`/admin/problems/{id}/tests/order`, `/webhooks/clerk`); no verbs except action sub-resources on a single
resource (`/admin/problems/{id}/publish`). Route parameters and query parameters are `camelCase`
(`{slug}`, `{id:guid}`, `?pageSize=`), JSON bodies `camelCase` (System.Text.Json web defaults), headers
`Title-Case` (`Idempotency-Key`, `Correlation-Id`).
**Check:** `Map{Get,Post,Put,Delete}("…")` literals must be lowercase kebab with `{camelCase}` params.

---

### NM-09 🟡 Data, messaging and config names

| Thing | Format | Examples |
|---|---|---|
| Tables / columns | snake_case, generated (don't hand-name — DM-03); tables plural | `users.external_id`, `outbox_messages.processed_at` |
| Migrations | `Phase{N}[A]_{Words_With_Underscores}` (`Initial` grandfathered) | `Phase1_Clerk_Users`, `Phase1_Problems_Users`, `Phase3A_Audit_Log` |
| NATS subjects | lowercase, `.`-separated, `{area}.{entity}.{event}` | `jobs.runs.created`, `results.graded` |
| NATS streams / durable consumers / buckets | `UPPERCASE` / kebab-case / kebab-case | `JOBS`, `api-results`, `problem-bundles` |
| Bundle keys | `{slug}/v{version}` | `sum-of-evens/v3` |
| Problem slugs | lowercase kebab-case, ≤ 64 chars | `merge-intervals` |
| Config keys | `PascalCase` sections (`Clerk:Issuer`), env vars `Section__Key`, `.env` vars `SCREAMING_SNAKE` | `Clerk__AuthorizedParties__0`, `CLERK_ISSUER` |
| Log templates | `PascalCase` properties, no interpolation | `"Outbox publish failed for {MessageId}"` |
| Telemetry / images / hosts | `codebench-{name}` / `codebench-{name}` / `{name}.codebench.localhost` | `codebench-api`, `codebench-sandbox-algorithms` |

**Check:** migration names (NM-09).

---

### NM-10 🟠 Test files mirror what they test

| Test kind | Path | Class |
|---|---|---|
| Handler unit test | `tests/Web.Api.UnitTests/{Feature}/{UseCase}HandlerTests.cs` | `{UseCase}HandlerTests` |
| Validator unit test | `tests/Web.Api.UnitTests/{Feature}/{UseCase}ValidatorTests.cs` | `{UseCase}ValidatorTests` |
| Other unit test | `tests/Web.Api.UnitTests/{SrcPath}/{TypeName}Tests.cs` — the **full** path under `src/Web.Api` | `Database/Seeding/ProblemEnumsTests`, `Common/JsonTextTests` |
| Integration (slice) | `tests/IntegrationTests/{Feature}/{UseCase}Tests.cs` | `CreateRunTests`, `GetSubmissionTests` |
| Integration (cross-cutting) | `tests/IntegrationTests/{SrcPath}/{Concern}Tests.cs` | `Authentication/ClerkTokenValidationTests`, `Common/CorsTests`, `Database/SubmissionPersistenceTests` |
| Worker / runner unit | `tests/{Worker,Sandbox.Runner}.UnitTests/{SrcPath}/{TypeName}Tests.cs` — one class per type | `Sandbox/ImagePullerTests`, `TestCases/ResultComparerTests` |
| Worker integration | `tests/Worker.IntegrationTests/{SrcPath}/{Type or Concern}Tests.cs` | `Sandbox/SandboxRunnerTests`, `Sandbox/HostileSubmissionsTests` |
| Architecture | `tests/ArchitectureTests/{Area}/{Topic}Tests.cs` | `BoundaryTests` |
| Test helpers | no `Tests` suffix; project-wide in the base class, feature-wide next to the tests | `TestJwt`, `BaseIntegrationTest.WithDbAsync`, `Submissions/SubmissionsApi`, `Submissions/SubmissionTestData` |

One test class per use case, not one per feature — the same unit as the slice (VS-01). Feature folders in
`Features/` drop the `Features/` prefix in `tests/` (`Problems/`, not `Features/Problems/`).
**Check:** every `*Tests.cs` contains at least one test; in the unit and integration projects its folder must
exist under `src/Web.Api` or `src/Web.Api/Features` (full relative path, so `Seeding/` or `Infrastructure/` fail);
a unit test names a type in that folder or a slice + `Handler`/`Validator`; an integration test in a feature folder
names a slice there (probe-tested 2026-12-06). The Worker and runner test projects mirror `src/Worker` /
`src/Sandbox.Runner` the same way; their unit tests name a type in that folder (added and probe-tested 2026-12-12).

---

### NM-11 🟠 Test method names

`{Subject}_Should_{Outcome}[_When_{Condition}]`, each part `PascalCase`, no other underscores:
`Handle_Should_ReturnNotProvisioned_When_NoLocalUserWasResolved`, `GetMe_Should_Return401_When_Anonymous`,
`Worker_Should_NotReferenceDatabaseOrApi`. Subject = the method under test (unit), the slice name
(integration) or the component (architecture). Supersedes the shorter wording in TS-02.
**Check:** every `[Fact]`/`[Theory]` method (NM-11).

---

### NM-12 🟡 File and folder names outside C#

| Where | Style | Examples |
|---|---|---|
| `docs/**`, `scripts/**`, `deploy/**`, `sandbox-images/**`, `.github/**`, skills | kebab-case | `api-contract.md`, `check-rules.ps1`, `docker-compose.dev.yml` |
| ADRs | `NNNN-kebab-title.md` | `0006-no-katabench-recon.md` |
| Guide tabs | `NN-kebab-title.md` | `02-backend-api.md` |
| Sandbox images | `{graderKind}.Dockerfile` | `algorithms.Dockerfile` |
| Problems | `problems/{slug}/problem.yaml` | `problems/sum-of-evens/problem.yaml` |
| Hostile cases | `tests/hostile-submissions/{kebab-case}/Solution.cs` + `expected.json` | `infinite-loop/` |
| **Exception:** `context/` | snake_case (working docs referenced by name in prompts — decided 2026-11-19) | `build_plan.md`, `code_rules.md` |
| **Exception:** well-known names | as the ecosystem expects | `README.md`, `CLAUDE.md`, `SKILL.md`, `Dockerfile`, `Directory.Packages.props`, `.env.example` |

**Check:** NM-12 over `docs/`, `scripts/`, `deploy/`, `sandbox-images/`, `.github/`.

---

### NM-13 🟡 Frontend names (`apps/web`, `apps/marketing`)

| Thing | Style | Examples |
|---|---|---|
| React components | `PascalCase.tsx`, named export of the same name (FE-09) | `ProblemList.tsx` → `export function ProblemList` |
| Hooks | `useCamelCase.ts` | `useProblems.ts`, `useSubmitCode` |
| Other modules | `camelCase.ts` | `api.ts`, `queryClient.ts`, `config.ts` |
| Tests | `{File}.test.ts(x)` next to the file | `ProblemList.test.tsx` |
| Feature folders | lowercase, singular-or-plural as in `features/` list (FE-02) | `features/problems`, `features/editor` |
| zod schemas / inferred types | `camelCaseSchema` / `PascalCase` | `problemSummarySchema` → `type ProblemSummary` |
| Props types | `{Component}Props` | `ProblemListProps` |
| Query keys | arrays starting with the resource (FE-03) | `['problems', filters]` |
| Astro pages / content entries | kebab-case | `how-it-works.astro`, `blog/first-post.md` |
| CSS tokens | `--cb-{role}` vars → Tailwind `{utility}-{role}` | `--cb-ink-muted` → `text-ink-muted` |
| zustand stores | `stores/use{Concern}Store.ts`, hook of the same name | `useDraftStore.ts` → `export const useDraftStore` |
| shadcn/ui primitives | kebab-case as generated, in `components/ui/` only (KD-07) | `components/ui/dropdown-menu.tsx` |

**Check:** activates with `apps/web` (FE-* section of `check-rules.ps1`); `components/ui/` is excluded from
the PascalCase / one-component-per-file checks.

---

### NM-14 🔵 Commits and branches

Conventional Commits: `feat:`, `fix:`, `chore:`, `docs:`, `test:`, `refactor:`, `ci:` + optional scope
(`feat(problems): …`). Branches `{type}/{short-kebab}` (`feat/clerk-auth`). Not machine-checked locally;
add commitlint in Phase 3 if it drifts.

---

# Automated Verification

**→ Run `powershell -File scripts/check-rules.ps1`.** Exits non-zero on any violation, so it can gate CI.

**Status as of 2026-11-19: all checked rules pass, no baselined deviations** (KD-01 closed in Phase 1.1).

```
ok   AR-01  No Domain/Application/Infrastructure layer projects
ok   AR-02  Worker has no database access
ok   AR-03  Contracts references no package or project
ok   AR-04  Sandbox.Runner references only Contracts (+ Roslyn/EF for graders)
ok   AR-05  No cross-feature Command/Query/Handler/Validator/Endpoint references
ok   AR-06  Web.Api does not reference Worker or Sandbox.Runner
ok   AR-08  No string-literal NATS subjects outside Contracts
ok   VS-01  Slice file = public static class {UseCase}
ok   VS-02  Handlers are internal sealed
ok   VS-03  No manual slice wiring, MediatR or IApplicationDbContext
ok   VS-05  Every Command has a nested Validator
info VS     slices=5 commands=3 queries=2
base DM-04  No DateTime.Now/UtcNow outside DateTimeProvider (1 accepted)
ok   DM-05  No [Table]/[Column]/[Key]/[MaxLength]/[Required] in Features
ok   EP-01  No throw in slice handlers (return Result.Failure)
ok   EP-03  Endpoints contain no data access
base EP-04  Every endpoint makes an explicit auth decision (3 accepted)
ok   EP-05  Every endpoint tagged via Tags constants
skip SB-01  Sandbox containers fully hardened (no SandboxRunner yet)
ok   SB-02  Host Docker socket never used by Worker
ok   SC-01  No secret values in source
skip FE-*   Frontend rules (apps/web not scaffolded yet)
ok   NM-01  One top-level type per file, named like the file
ok   NM-02  Namespace = root namespace + folder path (file-scoped)
ok   NM-04  Async suffix exactly on Task-returning methods (Handle excepted)
ok   NM-05  Middleware exposes InvokeAsync, not Invoke
ok   NM-07  Error codes Feature.Reason; cache keys lowercase a:b:{c}
ok   NM-08  Routes are lowercase kebab-case with {camelCase} parameters
ok   NM-09  Migrations named Phase{N}_{Words}
ok   NM-10  Test files mirror what they test
ok   NM-11  Test methods named {Subject}_Should_{Outcome}[_When_{Condition}]
ok   NM-12  kebab-case names in docs/, scripts/, deploy/, problems/, skills, CI
ok   XC-01  Central Package Management: no Version= in csproj
ok   XC-02  Every #pragma warning disable has a justification comment
ok   XC-03  No sync-over-async
```

### The baseline mechanism

`$Baseline` in the script maps a rule id to accepted `File.cs[:Line]` locations. A baselined hit reports
`base`; a hit anywhere else still fails, so a **new** instance of the same anti-pattern is caught. Every
baseline entry must have a KD-xx row below, and is deleted when its exit condition is met.

### Compiled checks (run with the test suite)

| Rule | Test |
|---|---|
| AR-02, AR-03 | `tests/ArchitectureTests/Layers/BoundaryTests.cs` (IL refs, the Worker's restore graph, only `ConnectionStrings:Nats`) + `scripts/rea-audit.ps1` RA-01 on the Worker's **publish** output (refs, `deps.json`, shipped DLLs, config-key literals, shipped appsettings) / RA-02 |
| AR-04 | `scripts/rea-audit.ps1` RA-03 — the build output **and** the runner copied out of the sandbox image (refs, `deps.json`, every DLL in `/opt/runner`; the image holds no problems/YAML, ADR 0005) |
| QY-04 over HTTP | `scripts/rea-audit.ps1` RA-07 — browse scenario, and a Run scenario on the live stack (grading profile): only visible tests, allowed fields only, no hidden fragments, no code echoed |
| CI (3.7) | `ci.yml` job `rea-audit`: `rea-audit.ps1 -Build -Ci -SkipLive -DriftBaseline <last green main artifact>` on ubuntu (REA pinned 6.7.0) — RA-01..06 fail the PR; RA-08 drift (members of API/Worker/Runner DLLs, web application graph) in the job summary. `rea-visual.yml` (PRs/main touching `apps/**`): stack up, `-Ci -OnlyLive -VisualBaseline <last main screenshots>` — RA-07 + RA-09 with a pixel diff (`--channelThreshold 8`); needs the `E2E_CLERK_*` repository variables |
| VS-02 (handlers/endpoints sealed) | `tests/ArchitectureTests/Layers/LayerTests.cs` |
| QY-04, EP-04 (admin), EP-07, DM-07, TS-03 | integration tests (added per phase) |
| SB-01..SB-06 | `tests/hostile-submissions/` via `scripts/test-sandbox.sh` (Phase 2) |

### Standard gates

```powershell
dotnet build CodeBench.slnx -c Release                    # zero warnings
dotnet test CodeBench.slnx                                # all green (Docker running)
dotnet format CodeBench.slnx --verify-no-changes          # XC-07 (CI runs it too)
powershell -File scripts/check-rules.ps1                  # rulebook (source) — Windows PowerShell 5.1 or pwsh; CI runs it on Linux (ci.yml `rules`)
powershell -File scripts/rea-audit.ps1                    # rulebook (shipped artefacts, REA) — RA-01..09, build plan Appendix D; audits the build above
                                                          # (RA-01 re-publishes the Worker from it with --no-build); -Build also builds + npm-builds first
dotnet list package --vulnerable --include-transitive     # audit debt
npm --prefix apps/web run lint; npm --prefix apps/web test -- --run   # once the app exists
```

---

# Review Checklist (paste into a PR)

```markdown
## Boundaries
- [ ] AR-02/03/04  Worker no DB · Contracts BCL-only · Runner refs Contracts only
- [ ] AR-05        No cross-feature slice references
- [ ] AR-07/08     Infra outside Features/ · no magic strings (subjects, tags, permissions, cache keys)

## Slices
- [ ] VS-01/02  One file, fixed nested shapes
- [ ] VS-04     Handler = use-case logic only
- [ ] VS-05     Every new command has a Validator
- [ ] VS-06/07  CancellationToken everywhere · no identity in request bodies

## Domain & data
- [ ] DM-01/02  Events raised in entity · guarded, idempotent transitions
- [ ] DM-03/05  Config in Database/Configurations · no attributes on entities
- [ ] DM-04     IDateTimeProvider, not DateTime.UtcNow
- [ ] DM-06     Migration created via tooling, applied ones untouched
- [ ] DM-09/10  Row-spanning limits under an advisory lock (deterministic race test) · capped text via Truncate

## Queries & caching
- [ ] QY-01/02  Projection to Response · no client-side evaluation
- [ ] QY-04     No hidden tests / reference solution on public routes
- [ ] QY-05     Cache keys from {Feature}CacheKeys · invalidation in every mutating command

## Endpoints & errors
- [ ] EP-01/02  Result + {Entity}Errors with correct ErrorType
- [ ] EP-03     Endpoint thin
- [ ] EP-04     Explicit auth decision
- [ ] EP-06/07  202 + idempotency + rate limit on work-creating writes · ownership enforced

## Pipeline & sandbox
- [ ] MQ-01..04 Outbox only · MsgId · idempotent consumers · ack last
- [ ] SB-01..06 Hardened containers · no host socket · timeout + finally remove · nonce parsing · hostile suite

## Security
- [ ] SC-01..06 No secrets · Clerk azp · roles in DB · explicit CORS · dev data dev-only

## Frontend
- [ ] FE-01/03/04 Strict TS · TanStack Query · all HTTP via lib/api.ts
- [ ] FE-15/16/17 zustand = UI state only · shadcn re-skinned via tokens · lucide named imports
- [ ] FE-05/08    Public config only · client guards are UX only
- [ ] FE-10/12    Accessible · lint/type/tests green

## Tests
- [ ] TS-01/02  Right test type, existing naming
- [ ] TS-03     Security-relevant behaviour has an integration test

## Naming
- [ ] NM-01/02  One type per file, file = type · namespace = folder path
- [ ] NM-04/05  Async suffix (Handle excepted) · middleware InvokeAsync
- [ ] NM-06/07  Role suffixes · error codes, permissions, cache keys
- [ ] NM-08/09  Routes kebab + {camelCase} · migrations Phase{N}_{Words}
- [ ] NM-10/11  Test files mirror slices · {Subject}_Should_{Outcome}[_When_{Condition}]

## Cross-cutting
- [ ] XC-01/02  No versions in csproj · suppressions justified
- [ ] XC-05     Deviations recorded (ADR / Decisions Log / KD)
- [ ] scripts/check-rules.ps1 passes

**Score:** ___ / 100
```

---

# Known Deviations (living list)

| ID | Deviation | Rationale | Exit condition |
|---|---|---|---|
| ~~KD-01~~ | ~~Template JWT issuing still present~~ | — | ✅ **Closed 2026-11-19** (Phase 1.1): slices, `TokenProvider`, `RefreshToken`, password hashing, `Jwt` config and `JWT_SECRET` deleted; baseline entries removed |
| KD-02 | `IDateTimeProvider.UtcNow` returns `DateTime` (UTC), guide uses `TimeProvider`/`DateTimeOffset` | Template convention; Npgsql maps UTC `DateTime` to `timestamptz` | None — deliberate. Revisit only if offsets are ever needed |
| KD-03 | Decorators registered with `TryDecorate` | Template's `Decorate` throws when a handler shape has no implementations (happened after removing Todos) | None — deliberate |
| KD-04 | Observability is one `grafana/otel-lgtm` container, not the five services in guide 05 | Same signals, one container, already in the template | Phase 4.2 if separate retention/scaling is needed |
| KD-05 | EF migrations marked `generated_code` in `.editorconfig` | Tool output fails IDE0161 under analyzer-strict | None — deliberate |
| KD-06 | Hidden tests travel over NATS (object store), not baked into images | Admin edits without image rebuilds (guide 09, ADR 0005) | None — deliberate; `backend` network stays internal-only |
| KD-07 | `src/components/ui/` (shadcn/ui) uses kebab-case files with several exports each (`card.tsx` → `Card`, `CardHeader`, …) and exports `cva` variants | Upstream shadcn layout; renaming breaks `npx shadcn add`/diff-based upgrades. Exempt from FE-09 / NM-13 file rules and from `react-refresh/only-export-components` (ESLint override for that folder only) | None — deliberate; everything outside `components/ui/` follows FE-09 / NM-13 |

---

# Changelog

| Version | Date | Change |
|---|---|---|
| 1.0 | 2026-11-18 | Initial rulebook for CodeBench: VSA template conventions + guide 00–09 boundaries + frontend standards; `scripts/check-rules.ps1` |
| 1.1 | 2026-11-19 | Part 12 Naming (NM-01…NM-14) + 10 automated checks; `.editorconfig` naming enforced (IDE1006); XC-02 check fixed (was vacuous: `#` lines skipped, `tests/` not scanned); TS-02 points to NM-11; KD-01 closed |
| 1.2 | 2026-11-22 | Frontend stack adds shadcn/ui, lucide-react, zustand: FE-15 (zustand = client UI state only), FE-16 (shadcn vendored + re-skinned via the token bridge), FE-17 (lucide named imports); FE-02 tree, FE-09/FE-11/NM-13 updated; KD-07 (`components/ui/` naming exception); RA-05 also rejects devtools hooks; check-rules FE-11/15/17 |
| 1.3 | 2026-11-23 | FE-13 extended: Astro uses Tailwind v4 via `@tailwindcss/vite`, the same `tokens.css` by relative import, `.astro` components mirroring the app's variants, `lucide-static`, no client framework; additional Docker build contexts; check-rules FE-11 + FE-13 cover `apps/marketing` |
| 1.4 | 2026-11-25 | FE-18 one brand: mark + icons from `docs/design/brand/` (favicon, apple-touch-icon, `Wordmark` geometry); check-rules FE-18 (probe-tested) |
| 1.5 | 2026-12-06 | Structure review before Phase 2.3: AR-07 placement map (where a new file goes; no catch-all extension classes, no `Infrastructure` folders); NM-06 rows for `{Concern}Extensions` and static feature helpers (`ProblemAccess`, `GradingJob`); AR-05 allows feature helpers as domain types; NM-10 mirrors the full source path and requires one integration class per slice — check tightened and probe-tested |
| 1.6 | 2026-12-06 | Code-review fixes for 2.2 become rules: DM-09 (row-spanning limits under an advisory lock, deterministic race test), DM-10 (`Truncate`, surrogate-safe), QY-03 paging overflow, EP-02 rows for `Unauthorized` (401 + challenge), `Forbidden` (403), `Unavailable` (503) |
| 1.7 | 2026-12-07 | SC-07 config placement (appsettings / Development / user-secrets / compose env); SC-01 check also scans committed `appsettings*.json` for passwords and credential URLs (probe-tested) |
| 1.8 | 2026-12-08 | PR #38 review: DM-07 extends `xmin` tokens to rows concurrent consumers write (`Submission`, `UserProblemProgress`); MQ-04 per-row backoff so failing rows can't starve the claim; SC-01 also catches JSON `"Password"` properties and `$`-prefixed literals (only whole `${VAR}`/`<…>` placeholders exempt) |
| 1.9 | 2026-12-10 | 2.7 runner: MQ-06 — the bundle carries the reference only for `$ref` tests; SB-04 protocol details (`RunnerProtocol`); SB-05 reference unloaded before user code, deterministic generators; AR-06 check matches `ProjectReference` only |
| 1.10 | 2026-12-10 | 2.9 worker: SB-03 — OOM kill is BudgetExceeded; `DOCKER_HOST` required, no default socket |
| 1.11 | 2026-12-10 | PR #42 review: SB-01 CPU floor (`NanoCPUs` never 0); SB-02 `DOCKER_HOST` tcp-only; SB-03 time-boxed attach/start/kill/remove; MQ-03 worker publish retry with AckProgress + image-readiness gate; SB-03 managed `OutOfMemoryException` → `BudgetExceeded` (CI failure) |
| 1.12 | 2026-12-10 | 2.10 hostile suite: SB-06 runs through the worker's `SandboxRunner`, reflection-based cases, message fragments, never-Accepted; `check-rules.ps1` SB-06 check |
| 1.13 | 2026-12-12 | Structure review after Phase 2: AR-07 placement map for Worker / runner / contracts (`TestCases/`, `StringExtensions`); NM-10 covers the Worker and runner test projects (one class per type; check extended); XC-07 LF + `dotnet format` (`.gitattributes`, CI step) |

> **Keeping this current:** when you accept a new trade-off, add it to *Known Deviations* with an exit
> condition. When you add a rule, give it an ID, a severity, a *why*, and a check. A rule without an
> automated check will not be followed.
