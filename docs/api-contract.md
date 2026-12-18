# API contract (CodeBench)

Our own design, consolidated from [guide/02-backend-api.md](guide/02-backend-api.md) and
[guide/09-seed-data-and-admin.md](guide/09-seed-data-and-admin.md). Errors are RFC 7807 ProblemDetails
(`CustomResults.Problem`); error codes are `"{FeaturePlural}.{Reason}"`. Writes that create work honour
an `Idempotency-Key` header. No third-party API informed this design (ADR 0006); reviewed 2026-11-18
against build plan §1.6/§2.2, guides 02/09 and `src/Contracts` (subjects and verdicts match).

## Public / learner

| Method | Route | Body / query | Response | Auth | Slice | Phase |
| --- | --- | --- | --- | --- | --- | --- |
| GET | `/problems` | `track`, `difficulty` (names, any case; unknown → 400 `Problems.InvalidFilter`), `q` (title/slug/tag), `sort` (`recommended` · `title` · `difficulty` · `newest`; unknown → `recommended`), `page` (≥ 1), `pageSize` (1–100, default 20) | `PagedList<ProblemSummary>` — Published only, cached 10 min | anonymous | `Problems/GetProblems` | 1 |
| GET | `/problems/{slug}` | – | `ProblemDetail` (statement, starter, signature, limits, **visible** tests, hidden count) · 404 `Problems.NotFound` if missing, not Published, or Pro and the caller isn't Pro/staff | anonymous; non-free problems: `plan = pro` or `admin:access` | `Problems/GetProblem` | 1 |
| GET | `/me` | – | `{ id, email, role, plan, permissions[] }` | signed in | `Users/GetMe` | 1 |
| POST | `/webhooks/clerk` | Svix-signed Clerk event (`user.created` / `user.updated` / `user.deleted`; others ignored) | 204 applied or ignored · 400 bad signature / payload · 503 `Clerk:WebhookSecret` unset | signature | `Users/HandleClerkWebhook` | 1 |
| POST | `/runs` | `{ problemId, code }` (code not blank, ≤ 64 000) | 202 `{ id }`, `Location: /submissions/{id}` · 400 validation · 401 `Submissions.SignInRequired` (with `WWW-Authenticate: Bearer`) · 403 `Submissions.NotAllowed` (signed in without `submissions:create`, i.e. disabled) · 404 `Problems.NotFound` (not Published, or Pro and the caller isn't Pro/staff) · 409 reused `Idempotency-Key` · 429 | anonymous for free problems (`anonymous-runs`: 5/min per IP; signed in: 20/min per user); non-free problems need sign-in | `Submissions/CreateRun` | 2 |
| POST | `/submissions` | `{ problemId, code }` (code not blank, ≤ 64 000) | 202 `{ id }`, `Location: /submissions/{id}` · 400 validation · 404 `Problems.NotFound` · 409 `Submissions.TooManyInFlight` (2 Submits Pending/Running; checked under a per-user lock, so concurrent requests can't overshoot) or reused `Idempotency-Key` · 429 | `submissions:create` (disabled → 403; `submissions`: 10/min per user) | `Submissions/CreateSubmission` | 2 |
| GET | `/submissions/{id}` | – | `SubmissionResult` · 404 `Submissions.NotFound` | owner with `submissions:read-own` (foreign id → 404); anonymous runs readable by their unguessable id | `Submissions/GetSubmission` | 2 |
| GET | `/me/submissions` | `problemId?`, `page` (≥ 1; any page past the end, up to `int` max, is an empty page), `pageSize` (1–100, default 20) | `PagedList<SubmissionSummary>`, newest first, Runs + Submits | `submissions:read-own` | `Submissions/GetMySubmissions` | 2 |
| GET | `/me/progress` | – | `Progress` | signed in | `Progress/GetProgress` | 7 |
| POST | `/webhooks/paddle` | Paddle-signed notification (subscription created / activated / updated / canceled / past due; others ignored) | **200** applied or ignored (Paddle counts only 200 as delivered; 204 would be retried) · 400 bad signature / payload · 503 webhook secret unset | signature | `Users/HandlePaddleWebhook` (sets `User.Plan`) | 7 |
| GET | `/health` | – | health report (Postgres, Redis, NATS) | anonymous | – | 1 |

### Shapes

```text
PagedList<T>     { items[], page, pageSize, totalCount, hasNextPage, hasPreviousPage }
ProblemSummary   { id, slug, title, track, difficulty, isFree, tags[], solved? (Phase 7) }
ProblemDetail    { id, slug, title, track, difficulty, isFree, version, signature, statementMarkdown,
                   starterCode, limits { timeoutSeconds, memoryMb },
                   visibleTests[] { name, args (JSON), expected? (JSON), expectedException?, compare,
                                    timeBudgetMs?, allocBudgetBytes? },
                   hiddenTestCount, planRules[]?, metrics[]? }
SubmissionResult { id, problemId, problemVersion, kind (Run|Submit),
                   status (Pending|Running|Graded|Failed),
                   verdict? (Accepted|WrongAnswer|CompileError|Timeout|BudgetExceeded|InternalError),
                   compilerOutput?, createdAt, gradedAt?,
                   tests[] { name, hidden, passed, elapsedMicros, allocatedBytes, message?, details? } }
                   (tests in problem order; hidden: message is "Hidden test failed." or null, details null;
                    the submitted code is not echoed)
SubmissionSummary { id, problemId, problemSlug, problemTitle, problemVersion, kind, status, verdict?,
                    createdAt, gradedAt? }
Me               { id, email, role (learner|author|admin), plan (free|pro), permissions[] }
```

Enums are camelCase strings everywhere: `track` (algorithms · database · refactoring · architecture ·
secureCoding · testWriting), `difficulty` (easy · medium · hard), `compare` (exact · unordered ·
unorderedNested · approx), `kind` (run · submit), `status` (pending · running · graded · failed), `verdict`
(accepted · wrongAnswer · compileError · timeout · budgetExceeded · internalError). Errors are `application/problem+json`; an unbindable query value is a 400.

Billing has no endpoints of ours: "Manage billing" links to Paddle's hosted customer portal, and only the
webhook above changes the plan (ADR 0008).

Hidden tests: only `name`, `passed`, timings and a generic message — never args or expected values.
`ProblemDetail` never contains hidden tests or the reference solution (integration-tested).

## Admin (`/admin`, requires `admin:access`)

| Method | Route | Extra permission | Slice |
| --- | --- | --- | --- |
| GET | `/admin/stats?days=14` | `stats:read` | `GetAdminStats` |
| GET | `/admin/problems?status=&track=&q=&page=&pageSize=` → `PagedList` of every status; a draft copy shows as `draftId` on its original | – | `ListProblems` |
| GET | `/admin/problems/{id}` (incl. hidden tests, reference; `ETag` header + body; `draftId` / `draftOfProblemId`) | – | `GetProblemForEdit` |
| POST | `/admin/problems` (creates Draft) → 201 + `Location` + `ETag` · 409 `Problems.SlugTaken` | `problems:write` | `CreateProblem` |
| PUT | `/admin/problems/{id}` with `If-Match: "<etag>"` (missing → 400) → 200 `{ id, eTag, draftOfProblemId }`. Draft: edited in place. **Published: the edit becomes its draft copy** (new `id`; learners keep the live version). 409 `Problems.VersionMismatch` (stale) · `DraftExists` · `NotEditable` (archived) · 400 `SlugLocked` (slug of an ever-published problem) | `problems:write` | `UpdateProblem` |
| POST | `/admin/problems/{id}/validate` (Drafts with ≥ 1 test) → 202 `{ validationId, fingerprint }` + `Location: /admin/problems/{id}/validation`; runs the reference through the worker | `problems:write` | `ValidateProblem` |
| GET | `/admin/problems/{id}/validation` → latest run `{ id, status (pending·passed·failed), verdict?, compilerOutput?, isCurrent, tests[] { name, hidden, passed, elapsedMicros, allocatedBytes, message?, timeBudgetMs?, allocBudgetBytes? } }` · 404 `Problems.NoValidation` | – | `GetProblemValidation` |
| POST | `/admin/problems/{id}/publish` → 200 `{ id, slug, version }` (a draft copy publishes onto its original: same id/slug, version + 1). 409 `Problems.NotValidated` (never / running / failed / changed since) · `NoVisibleTest` · `AlreadyPublished` · `CannotPublishArchived` · `VersionMismatch` | `problems:publish` | `PublishProblem` |
| POST | `/admin/problems/{id}/archive` → 204 (idempotent; also deletes its draft copy; clears `problems:*`) · Draft → 409 | `problems:publish` | `ArchiveProblem` |
| DELETE | `/admin/problems/{id}` (Drafts only, incl. a draft copy = discard edits) → 204 · else 409 `Problems.CannotDelete` | `problems:delete` | `DeleteProblem` |
| POST/PUT/DELETE | `/admin/problems/{id}/tests[/{testId}]` — **Drafts only** (a Published problem → 409 `Problems.NotEditable`; edit its draft copy). POST → 201 `{ id, order }` + `Location` (appended); PUT → 200 `{ id, order }`; DELETE → 204. Foreign / unknown test → 404 `TestCases.NotFound`; duplicate name → 409 `TestCases.NameTaken` | `tests:write` | `CreateTestCase`, `UpdateTestCase`, `DeleteTestCase` |
| PUT | `/admin/problems/{id}/tests/order` with `{ testIds: [...] }` (every test exactly once) → 204 · else 400 `TestCases.OrderMismatch` | `tests:write` | `ReorderTestCases` |
| POST | `/admin/problems/import` — raw `problem.yaml` body (the seed format, ≤ 512 KB) → 201 `{ id, slug, eTag, testCount }` + `Location`, a **Draft**; 400 `Problems.InvalidYaml` (unreadable or a content rule broken) · 409 `Problems.SlugTaken` | `problems:write` | `ImportProblemYaml` |
| GET | `/admin/problems/{id}/export` → `application/yaml` download `{slug}.problem.yaml` (incl. reference and hidden tests; problem and tests from one snapshot). Re-imports to the same content **when it is a complete problem**: import (like a seed file) needs at least one test and one visible test, which a draft in progress may not have yet | – | `ExportProblemYaml` |
| GET | `/admin/users?q=&role=&page=&pageSize=` → `PagedList` (email, role, plan, disabled, demo, joined, solved count, last active) | `users:manage` | `ListUsers` |
| PUT | `/admin/users/{id}/role` `{ role }` and `/admin/users/{id}/disabled` `{ disabled }` → 204 (takes effect on the user's next request); own account → 409 `Users.CannotChangeOwnAccount` | `users:manage` | `ChangeUserRole`, `DisableUser` |
| GET | `/admin/submissions?userId=&problemId=&verdict=&kind=&from=&to=&page=` → `PagedList` (with email + slug) · `/admin/submissions/{id}` → code + every result incl. hidden details | `submissions:read-all` | `ListAllSubmissions`, `GetAnySubmission` |
| POST | `/admin/submissions/{id}/regrade` → 202 `{ id }` (a new submission of the same code against the current live version) | `submissions:read-all` | `RegradeSubmission` |
| GET | `/admin/audit?entity=&entityId=&actor=&page=` → `PagedList` (action, entity, actor + email, before/after JSON) | `stats:read` | `ListAuditLog` |

Conflicts: stale `If-Match` → 409; publish without a passing validation → 409.

## Messaging (NATS JetStream)

| Stream | Subjects | Durable consumer | Consumer |
| --- | --- | --- | --- |
| `JOBS` | `jobs.runs.created`, `jobs.submissions.created` | `graders` | Worker(s) |
| `RESULTS` | `results.graded` | `api-results` | API |

Object store `problem-bundles`: key `{slug}/v{version}`, plus `{slug}/validate-{fingerprint}` for an admin's validation
of a draft (3A.4; the job names it in the optional `GradeRequested.bundleKey`, version 0). Records: `src/Contracts`
(`GradeRequested`, `GradeCompleted`, `TestOutcome`).
