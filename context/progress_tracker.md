# CodeBench — Progress Tracker

Companion to `context/build_plan.md` (rev. 2 — items are grouped under the same step numbers) and
`docs/guide/07-roadmap.md` (same phases, plus Phase 3A from guide 09). Tick each box as you complete it.
Every phase ends with a **Gate** — commands that must pass before you move on. Run
`powershell -File scripts/check-rules.ps1` **and** `powershell -File scripts/rea-audit.ps1` at every gate.

**Legend:** `[ ]` todo · `[x]` done · `[~]` in progress · `[!]` blocked (add a note in the Blockers Log) · `[-]` skipped on purpose (not counted; reason in the Decisions Log)
**Tracks:** 🔍 = REA self-audit (build plan Appendix D) · 🎨 = original design (`docs/design/`)

**Status:** **Phase 1 complete — 60/60 (2026-12-04).** Gate re-verified 2026-12-04: compose `--profile app` up + migrate + seed, `/health` healthy, all tests green, check-rules (no KD-01 baseline), rea-audit RA-01..07 + RA-09 ok, signed in via Clerk through Traefik (webhook 204, `/me` 200). One manual look left: open `sum-of-evens` **signed in** in light + dark (signed-out renders are in RA-09 / docs/images). Phase 2: 2.1 ✅, 2.2 ✅ (2026-12-06; structure review + code-review fixes, code_rules 1.6), 2.3 ✅, 2.4 ✅, 2.5 ✅, 2.6 ✅ (2026-12-07), PR #38 review fixes (2026-12-08), 2.7 ✅, 2.8 ✅, 2.9 ✅, PR #42 review + CI fixes, 2.10 ✅, 2.11 ✅ (2026-12-10), PR #43 review fixes (2026-12-11), 2.12 ✅, 2.13 ✅ (2026-12-12). Gate 2 — remaining manual check: signed-in Submit of a LINQ solution fails the 1 KB budget. Phase 3: 3.1 ✅, 3.2 ✅ (first push verified 2026-12-13), 3.3 ✅, 3.4 ✅ (set the E2E_CLERK_* repository variables), 3.5 ✅ (3.5.1 branch protection skipped by decision, 2026-12-15). 3.6 ✅ incl. rollback test (2026-12-13), 3.7 ✅ (2026-12-14; PR #56 green incl. `rea-audit`, merged). **Phase 3 complete — 19/19.** Next: Gate 3 check, then 3A Admin Console
**Started:** 2026-11-17 **Last updated:** 2026-11-23

---

## Progress Summary

| Phase | Title | Items | Done | Gate |
|---|---|---|---|---|
| 0 | Setup & self-audit baseline | 23 | 23 | Release build clean, tests green, infra `up`, RA-01..03 ok |
| 1 | Walking Skeleton | 60 | 60 | Signed in via Traefik, problem visible in own design; RA-04..07, 09 ok |
| 2 | Algorithms Grading | 56 | 56 | Algorithms graded with time + allocations; hostile suite; RA-01/03 on publish output |
| 3 | CI/CD | 19 | 19 | Merge → GHCR images; `update.sh` deploys + rolls back; `rea-audit` CI job |
| 3A | Admin Console | 28 | 0 | Create → validate → publish → learner solves; admin code lazy-only |
| 4 | Observability & Hardening | 17 | 0 | One trace API → NATS → worker; backup restored; release audit gate |
| 5 | Database Grader | 13 | 0 | EF Core problem graded on plan rules, SQL shown |
| 6 | More Graders | 11 | 0 | One problem per grader live |
| 7 | Product Polish | 10 | 0 | Progress, paths, plans, sandbox payment |
| | **Total** | **237** | **158** | |

---

## Phase 0 — Setup & self-audit baseline  ·  plan §0 · guide 01 ("own builds"), 07 §0, 08

### 0.1 Toolchain
- [x] **0.1.1** .NET SDK 10.x — `dotnet --list-sdks`
- [x] **0.1.2** Node.js 24 LTS + npm (24.18.0; REA recommends 24.22.1+ — upgrade when convenient)
- [x] **0.1.3** Docker Desktop installed (WSL2 backend, ≥ 8 GB RAM)
- [x] **0.1.4** Docker Desktop **running** — Engine 29.1.3, 16 GB (2026-11-18)
- [x] **0.1.5** `dotnet-ef` available — 10.0.11

### 0.2 Bootstrap the template
- [x] **0.2.1** Solution renamed to `CodeBench.slnx`; Todos sample removed
- [x] **0.2.2** Clean `Initial` migration; `TryDecorate` fix (KD-03); migrations `generated_code` (KD-05)
- [x] **0.2.3** `codebench` names in appsettings, compose, test factory

### 0.3 Monorepo layout
- [x] **0.3.1** `apps/`, `src/{Contracts,Worker,Sandbox.Runner}`, `sandbox-images/`, `problems/`, `deploy/`, `docs/{guide,adr}`, `scripts/`
- [x] **0.3.2** `src/Contracts` — `Subjects`, `GradeRequested` (+ `ProblemVersion`), `TestOutcome`, `GradeCompleted`, `Verdicts`
- [x] **0.3.3** `BoundaryTests` (Worker no DB, Contracts BCL-only) + `scripts/check-rules.ps1`
- [x] **0.3.4** `CLAUDE.md` extended with CodeBench invariants; `context/` docs written

### 0.4 🔍 REA self-audit setup
- [x] **0.4.1** No third-party recon — Katabench Terms reviewed, ADR 0006, `docs/recon.md`; `feature-map.md` + `api-contract.md` from own design
- [x] **0.4.2** REA CLI 6.7.0 installed; `rea doctor`: node + host ok (native engines not needed); `inspect-managed-artifact` proven on `CodeBench.Worker.dll`
- [x] **0.4.3** REA registered with Claude Code (`npx rea-agents@latest setup`), restarted, tools visible
- [x] **0.4.4** Evidence in `artifacts/rea/` (git-ignored); convention `--format json --filter-output …` (no token windows)
- [x] **0.4.5** `scripts/rea-audit.ps1` (`-Build`, `-Ci`, `-UpdateBaseline`) — RA-01 (refs + `deps.json`), RA-02, RA-03 live, RA-04..07/09 `skip`, RA-08 reference drift (info). Negative-tested: planting `Npgsql.EntityFrameworkCore.PostgreSQL` in the Worker → RA-01 FAIL via `deps.json` (DLL refs alone stayed clean)
- [x] **0.4.6** Baseline in `artifacts/rea/baseline/` + `manifest.json` (commit a95e6be, rea 6.7.0); re-run reports all refs unchanged

### 0.5 Accounts & keys
- [x] **0.5.1** Clerk dev instance: issuer, publishable key (`CLERK_PUBLISHABLE_KEY`), secret key in `deploy/.env`; dev issuer in `appsettings.Development.json` — webhook secret in 1.4.3
- [x] **0.5.2** `deploy/.env` from `.env.example`; hex secrets; `POSTGRES_PASSWORD=codebench`; `ADMIN_BOOTSTRAP_EMAIL` set

### 0.6 Version control
- [x] **0.6.1** `git init`; first commit; `deploy/.env`, `bin/`, `obj/` not tracked
- [x] **0.6.2** Public GitHub repo pushed; secret scanning + push protection on (verified via `gh api`)
- [x] **0.6.3** `docs/designs/` (third-party screenshots) git-ignored — not committed, not a design reference (ADR 0006 addendum)

> **🚦 GATE 0:**
> ```powershell
> dotnet build CodeBench.slnx -c Release      # 0 warnings
> dotnet test CodeBench.slnx                  # all green — Docker must be running
> powershell -File scripts/check-rules.ps1    # passes
> powershell -File scripts/rea-audit.ps1      # RA-01..03 ok, rest skip
> docker compose -f deploy/docker-compose.yml -f deploy/docker-compose.dev.yml --env-file deploy/.env up -d
> ```
> **Last run 2026-11-18:**
> - [x] Release build — 0 warnings, 0 errors
> - [x] `dotnet test` — 23/23 (Architecture 4, Unit 12, Integration 7)
> - [x] `check-rules.ps1` — all checked rules pass (2 KD-01 baselines; SB-01/FE skipped as expected)
> - [x] Infra up: traefik (v3.6), postgres :15432 (healthy), redis :16379 (PONG), nats (JetStream), observability (healthy)
> - [x] `rea-audit.ps1` RA-01..03 ok (2026-11-19)
> - [x] REA tools visible in Claude Code
>
> ✅ **Gate 0 passed 2026-11-19.**

---

## Phase 1 — Walking Skeleton  ·  plan §1 · guide 02 §1–3,5,8,9 · 04 · 05 · 09

### 1.0 🎨 Design foundation (before 1.8; doesn't block 1.1–1.7)
- [x] **1.0.1** `docs/design/brief.md` — audience, 5 principles (numbers first, calm editor, honest feedback, keyboard first, budgets up front), voice & tone, `codebench▍` wordmark
- [x] **1.0.2** `docs/design/tokens.css` — Tailwind v4 `@theme inline` colour roles light + dark; all text pairs ≥ 5.59:1, control borders/focus ≥ 3.56:1 (measured, recorded); type, radius, shadow
- [x] **1.0.3** `docs/design/pages.md` + wireframes `catalog.md`, `editor.md` (states, behaviour, < 72 rem layouts)
- [x] **1.0.4** `docs/design/components.md` — Button, Badge, Difficulty/Track/VerdictBadge, BudgetBar (`role="meter"`), Tabs, DataTable, EmptyState, Spinner, CodePane, ThemeToggle, Kbd + Monaco theme

### 1.1 Clerk replaces template JWT (closes KD-01)
- [x] **1.1.1** Register/Login/Refresh, `RefreshToken`, `TokenProvider`, password hashing, `GetUserById`/`GetUserByEmail`, `Jwt` config, `JWT_SECRET` deleted (19 files); migration `Phase1_Clerk_Users`
- [x] **1.1.2** `AddJwtBearer` via `IOptions<ClerkOptions>`: `Authority = Clerk:Issuer`, `MapInboundClaims = false`, issuer + signature + lifetime validated (`ValidateAudience = false` justified, CA5404)
- [x] **1.1.3** `azp` checked in `OnTokenValidated` (`AuthorizedPartyValidator`: case-insensitive, trailing-slash tolerant, missing → reject)
- [x] **1.1.4** `IUserContext.ExternalId` (`sub`) + `UserId`/`TryGetUserId`, resolved once per request by `UserResolutionMiddleware`, cached `users:ext:{sub}` (misses not cached)
- [x] **1.1.5** `ClerkOptions` `ValidateOnStart`: https issuer, rejects the `YOUR-INSTANCE` placeholder, origins must be http(s) — verified the API refuses to start
- [x] **1.1.6** KD-01 baseline entries removed; `check-rules.ps1` passes with an empty baseline

### 1.2 Entities
- [x] **1.2.1** `User` — `ExternalId` (unique), `Email`, `Role`, `Plan`, `IsDisabled`, `IsDemo`, `CreatedAt`; `Create`, `CreateDemo` (`seed|…`), `ChangeRole` (idempotent, raises event), `Disable`/`Enable`; DB defaults `Learner`/`Free`
- [x] **1.2.2** `Problem` — slug unique, status/version, signature, statement, starter, reference, `Limits` (jsonb), `Tags` (`text[]`), sort order, schema/seedSql/model, plan rules/metrics (jsonb), `xmin` shadow `RowVersion`; `CreateDraft(ProblemContent, …)`
- [x] **1.2.3** `TestCase` — args/expected jsonb, `ExpectedException`, `Compare`, budgets, hidden, order; exactly-one-expectation guard + DB check; unique `(problem_id, name)`; cascade delete
- [x] **1.2.4** `RolePermission` (composite key); enums `Role`, `Plan`, `ProblemStatus`, `Track`, `Difficulty`, `GraderKind`, `CompareMode` (stored as text)
- [x] **1.2.5** `Problem.Publish()` (Draft → Published v+1, idempotent, Archived → 409) / `Archive()` (idempotent, Draft → 409); `ProblemErrors`, `UserErrors`; Created/Published/Archived + User Created/RoleChanged events
- [x] **1.2.6** 4 configurations; migration `Phase1_Problems_Users` (5 check constraints, xmin not created as a column) applied to dev DB; 26 unit + 6 Postgres integration tests (round-trip, unique slug, stale `xmin` → concurrency exception, check constraint, cascade, defaults)

### 1.3 Roles & permissions
- [x] **1.3.1** `RoleSeeder` syncs the learner/author/admin matrix (adds missing, removes stale, concurrent-safe `ON CONFLICT`); runs before requests via `RoleSeederHostedService`; clears the `permissions` cache tag on change; clear error if the schema is missing — verified on dev (20 rows) and an unmigrated Production DB
- [x] **1.3.2** `PermissionProvider(db, cache)` loads by `ExternalId` (users.role ⋈ role_permissions), cached 5 min under `permissions:{externalId}` (tagged), none for disabled users, unknown users not cached; `GET /me` now lists real permissions
- [x] **1.3.3** `Authorization/Permissions` — 11 constants + `All`; `RolePermissionMatrix` = guide 09 table (unit-tested exactly); template `Features/Users/Permissions.cs` removed

### 1.4 User sync
- [x] **1.4.1** `UserResolutionMiddleware` provisions on a miss via `UserProvisioner` (email from the custom `email` claim; learner, or admin when the email is in `Admin:BootstrapEmails` **and** `email_verified` is true; concurrent first requests → one row)
- [x] **1.4.2** `Users/HandleClerkWebhook` — `ClerkWebhookVerifier` (Svix, raw body, before parsing) in the endpoint; handler: created/updated → upsert + email sync (out-of-order safe, never changes roles), deleted → `User.MarkDeleted` (soft delete, anonymised, disabled) + cache drop; unknown types → 204; migration `Phase1_User_Deletion`
- [x] **1.4.3** **You:** add session-token claims + webhook endpoint in the Clerk dashboard, set `CLERK_WEBHOOK_SECRET` / user-secret, send a test event (steps in build plan 1.4) — done 2026-12-04: endpoint via `cloudflared` quick tunnel (`--http-host-header api.codebench.localhost`), events `user.*`; a real `user.created` arrived → **204**, user created and promoted to **admin** via `Admin:BootstrapEmails` (verified email — fail-closed path passed); sign-in → `GET /me` **200**. Secret also proven by a locally Svix-signed ignored event (204). Needed the Clerk Core 3 upgrade first (Core 2 sign-in disabled by Clerk)

### 1.5 Seeding from `problems/`
- [x] **1.5.1** `YamlDotNet` 18.1; `YamlToJsonConverter` keeps scalar types (plain → number/bool/null, quoted → string, CRLF → LF) → `ProblemDefinition`/`TestDefinition` (unknown keys rejected) + `ProblemDefinitionValidator`; all 6 repo files unit-tested
- [x] **1.5.2** `ProblemSeeder` — insert-only (existing slug skipped, DB edits never overwritten), all files validated before any insert, one transaction per problem, race-safe, Published v1, clears the `problems` cache tag
- [x] **1.5.3** `SeedCommand`: `--seed` (role matrix + problems, then exit; 0 ok / 1 failed / 2 refused), `--seed-demo` refused outside Development (demo seeder itself = 3A.7); path from `Seeding:ProblemsPath` → `/problems` → `{repo}/problems`; verified on the host **and** in the container (`docker compose --profile app run --rm api --seed` read the `/problems` mount, re-inserted a deleted problem); unexpected failures (DB down) exit 1, not a crash
- [x] **1.5.4** Dev DB: `sum-of-evens`, `first-unique-char`, `merge-intervals`, `top-k-words` Published v1 (5/5/5/3 tests); `customers-since`, `shipping-cost-refactor` deferred automatically by grader (`ProblemSeeder.ImplementedGraders`)

### 1.6 Slices
- [x] **1.6.1** `Problems/GetProblems` — `PagedList`, track/difficulty (any case, unknown → 400), search title/slug/tag (parameterised), sort allow-list, page/pageSize clamped (≤ 100), Published only, cached `problems:list:{hash}` 10 min
- [x] **1.6.2** `Problems/GetProblem` — visible tests only + `hiddenTestCount`, no reference (type-level guard test), Pro gating (Pro plan or `admin:access`, else 404) after a caller-independent `problems:{slug}` cache
- [x] **1.6.3** `Users/GetMe` — id, email, role, plan, permissions (DB matrix), `NotProvisioned` 404
- [x] **1.6.4** `ProblemCacheKeys` — `List(hash)`, `BySlug`, `Tag`; every entry tagged; seeding clears the tag

### 1.7 Infrastructure wiring
- [x] **1.7.1** Redis as HybridCache L2 (`Common/Caching/RedisExtensions`, public `RedisCache` registered directly; dev: `localhost:16379` + password via user-secrets; unconfigured → L1-only + `/health` Unhealthy). `CachingTests`: L2 is Redis, read-through with L1 bypassed, one HybridCache instance
- [x] **1.7.2** Health checks `postgres` / `redis` / `nats` at `/health` (5 s timeout each; own `RedisHealthCheck` + `NatsHealthCheck` on NATS.Net 3.4). `HealthTests` green against Testcontainers Redis + NATS
- [x] **1.7.3** CORS: exact-origin validation in `ReadAllowedOrigins` (wildcard / path / trailing slash / no scheme fail startup; blanks dropped); unit tests + `CorsTests` preflight (4 listed origins allowed with credentials, 3 foreign denied)
- [x] **1.7.4** `--migrate` (`Database/MigrateCommand`): applies pending migrations, exits 0 (verified twice vs compose Postgres: "up to date") / 1 (verified with an unreachable DB); `--migrate --seed` chains

### 1.8 React app
- [x] **1.8.1** Vite React-TS in `apps/web`; strict tsconfig + `@/*` alias; ESLint (ts strict, react-hooks, jsx-a11y; `react-refresh` override for `components/ui/`, KD-07); `build.sourcemap: false`; deps incl. `zustand`, `lucide-react` (ADR 0007) — ESLint 9 (jsx-a11y doesn't support 10) + TypeScript 6.0 (typescript-eslint doesn't support 7) instead of create-vite's oxlint/TS 7; `strictTypeChecked`, zero warnings; Vitest + MSW 3
- [x] **1.8.2** `config.ts` (runtime `window.__CONFIG__` + `VITE_*` fallback) and `index.html` loads `/config.js` — `public/config.js` dev stub; `isDev` exported for FE-15; pre-paint theme script in `index.html`
- [x] **1.8.3** `lib/api.ts` — `useApi` (token per request), `ApiError` from ProblemDetails — also zod parse per call (FE-06), `ApiError.network`, `lib/auth.ts` `useSession()` wrapper (mocked in tests), `lib/queryClient.ts` (no retry on 4xx)
- [x] **1.8.4** 🎨 `tokens.css` wired into Tailwind (incl. shadcn bridge; `init`'s default palette deleted); `shadcn init` + `add` primitives, reviewed and re-skinned (FE-16); shared components from `components.md` with lucide icons; zustand `useThemeStore` + `useDraftStore` (FE-15); Monaco theme from tokens; light/dark — `components.json` written by hand (Radix, new-york); every primitive re-skinned (no `bg-accent` hovers, `text-white`, `bg-black`, ring halos, `next-themes`); `danger` = `bg-fail text-surface`; Clerk `@clerk/themes` shadcn theme mapped onto `--cb-*`; Monaco bundled locally (no jsDelivr), C# grammar only, lazy chunk
- [x] **1.8.5** `main.tsx` providers; routes `/`, `/problems/:slug`, `/sign-in/*`, `/sign-up/*`, `/me` — ClerkProvider inside the root route (router-aware `routerPush`/`routerReplace`); editor route `lazy()`; skip link; 404 + error pages; MissingConfig screen when the key is absent
- [x] **1.8.6** Catalog page per wireframe (TanStack Query, filters) — URL-driven filters (track/difficulty/q/sort/page), search debounced 250 ms, < 72 rem filters dialog, 6 skeleton rows, EmptyState + Clear, ProblemDetails error + Retry, pagination
- [x] **1.8.7** Editor page per wireframe — statement pane + Monaco (`csharp`) + starter code + `localStorage` drafts — budgets card, examples (param names from the signature), hidden count only, resizable + remembered split (keyboard splitter), Reset confirm (focus back to editor), drafts debounced 500 ms (zustand persist `codebench-drafts`), Run/Submit disabled with "Grading arrives in Phase 2"
- [x] **1.8.8** Dockerfile, `nginx.conf`, `docker/40-config.sh` (publishable key only) — `40-config.sh` JSON-escapes values and refuses a non-`pk_` key; CR-stripped in the image (`.gitattributes` `*.sh eol=lf`); security headers; image built + smoke-tested (config.js, SPA fallback, cache headers, no `.map`)

### 1.9 Astro site
- [x] **1.9.1** Astro minimal + Tailwind **v4 via `@tailwindcss/vite`** (not `@astrojs/tailwind`) + sitemap + mdx, `output: 'static'`, no client framework (ADR 0007) — scaffold installed **Astro 7**; `astro check` (0 errors) + `@astrojs/rss`; build ships **0 JS files** (one CSS + a 4-line inline theme script); scripts chained explicitly (npm 12 skips `pre*`/`post*`); scaffold's `AGENTS.md` (suggests framework islands) and `.vscode/` removed
- [x] **1.9.2** 🎨 Same `tokens.css` by relative import (incl. shadcn bridge); `.astro` Button/Badge/DifficultyBadge mirror the app's variants; `lucide-static` icons; dark mode via `prefers-color-scheme`; pages per `pages.md`; all copy original — also TrackBadge, VerdictBadge, BudgetBar, Wordmark, `format.ts` mirrored; `<details>` mobile menu (no JS); skip link; screenshots light/dark/mobile checked, no console errors. **Bug fixed in both apps:** BudgetBar labels wrapped mid-number (`1 / 000 µs`) → `whitespace-nowrap`
- [x] **1.9.3** Catalog generated from `problems/*/problem.yaml` (summaries only) — field **allow-list**; only live-grader problems (`LIVE_GRADERS` = `ProblemSeeder.ImplementedGraders`, so `customers-since`/`shipping-cost-refactor` wait); test *counts* only; `scripts/verify-dist.mjs` fails the build on any reference line / hidden-test value / seed SQL / source map in `dist/` (probe-tested: planted leak → exit 1)
- [x] **1.9.4** Pages: home, problems, problem detail, how-it-works, pricing, blog + RSS, legal — home example result uses illustrative numbers + generic test names (no seed-problem data); how-it-works carries a "grading switches on next release" status note; pricing has no invented price ("announced at launch"); blog post's example deliberately isn't a catalog problem; 404 page; sitemap (404 excluded)
- [x] **1.9.5** Deep links with `?entry=`; Dockerfile (additional build contexts `design` + `problems`, final image `dist/` only) + nginx — `appLink()` in `src/config.ts` (only `import.meta.env` reader); image built via compose and smoke-tested: pages 200, unknown + deferred problems 404 (Astro 404 page), security headers, `/_astro/` immutable, HTML `no-cache`

### 1.10 Compose & CI
- [x] **1.10.1** `--profile app` builds and serves api, web, marketing through Traefik — one-shot `api-migrate` (`--migrate --seed`, `api` waits for `service_completed_successfully`); `x-api-env` anchor shared; `GSS Encryption Mode=Disable` (Kerberos probe noise). Smoke-tested via Traefik: site + problem page, app catalog + editor (real `GET /problems*` from `api.codebench.localhost`, no console errors in Chromium), `config.js` public values only, `/health` Healthy (postgres/redis/nats), `/me` 401, CORS preflight from the app origin allowed, Traefik dashboard. Clerk sign-in through Traefik not exercised (needs your browser session — part of the Phase 1 gate)
- [x] **1.10.2** CI frontend job enabled; Dependabot npm entries added — matrix web/marketing: `npm ci` → lint → `check` → test → build (marketing build includes `verify-dist`); all steps run green locally; new `compose-build` job builds the three `app` images from `.env.example`; Dependabot npm (minor+patch grouped per app) + docker for `apps/web`, `apps/marketing`. Fixed invalid YAML from the old snippet (`${{ }}` inside a `{ }` flow map) here and in guide 06
- [x] **1.10.3** Hosts-file entries for `*.codebench.localhost` (PowerShell 5.1 doesn't resolve them) — `scripts/add-hosts.ps1` (marked idempotent block, `-Remove`, self-elevates via UAC when not admin). Run 2026-11-25: all five names → 127.0.0.1 for .NET; `Invoke-WebRequest` (PS 5.1) gets 200 from `api…/health`, `app…`, `codebench.localhost`

### 1.11 Tests
- [x] **1.11.1** Unit: handler tests for all four Phase 1 slices (`GetProblems`, `GetProblem`, `GetMe`, `HandleClerkWebhook`) + validator tests for the one command
- [x] **1.11.2** Integration: `TestJwt` (RSA-signed `iss`/`sub`/`azp`/`exp`) through the **real** JwtBearer pipeline (static OIDC config); 7 token tests (valid, trailing slash, wrong/missing azp, wrong issuer, expired, untrusted key)
- [x] **1.11.3** Integration: raw JSON of `GET /problems/sum-of-evens` has no hidden test names, `$gen` args, reference body or the word "reference"; `hiddenTestCount: 2`
- [x] **1.11.4** Integration: anonymous catalog 200 (order, enums as strings, filters, clamp, 400s); `GET /me` 401 anonymous, 200 signed in, 404 not provisioned, miss not cached
- [x] **1.11.5** Frontend: Vitest + MSW test for the catalog — `apps/web/src/features/problems/ProblemList.test.tsx` (written in 1.8.6): 7 tests — rows with track/difficulty/Free-Pro as text, URL filters sent to the API, unknown filters dropped, empty state + clear, ProblemDetails error + retry, paging, debounced search (green 2026-11-28)

### 1.12 🔍 REA audits
- [x] **1.12.1** RA-04 — `Web.Api.dll` + `CodeBench.Worker.dll` ldstr literals: no secret-shaped values — `inspect-managed-members` filtered to `user_strings` (evidence KB, not the 8 MB dump); 10 precise patterns (sk_, whsec_, pk_live_, GitHub/Paddle/AWS, private keys, connection-string / Redis / URL credentials); 561 API literals clean. Probe: planted DLL → 3 findings
- [x] **1.12.2** RA-05 — `apps/web/dist`: no source maps, no secret literals, `pk_` only via `config.js`, routes = `routes.tsx` — REA application graph (semantic graph capped: 87 s → 42 s) for entry vs lazy chunks (admin exports must not be in the entry chunk) + full-file scan; **found a real issue:** local `npm run build` baked the Clerk key from `.env.local` (Docker image was clean) → `config.ts` VITE_* fallback now dev-only. Probe: 4 plants → 4 findings
- [x] **1.12.3** RA-06 — `apps/marketing/dist`: no hidden-test values or reference solutions — REA graph must show **zero** JS modules/assets (FE-13) + `verify-dist.mjs`; hidden material now from one module, `apps/marketing/scripts/hidden-fragments.mjs` (build guard and audit share it). Probe: planted script + reference line → both found
- [x] **1.12.4** RA-07 — own-app browser scenario (catalog → problem): no hidden data in any response — REA `capture-browser-scenario` (Playwright, response bodies): every body vs 40 hidden fragments, API JSON vs reference/hidden/$gen markers, `/problems/{slug}` visible tests = YAML exactly and `hiddenTestCount` = YAML; coverage guard (fails if the two API bodies weren't captured). Probe: YAML marks a visible test hidden → list + count findings
- [x] **1.12.5** RA-09 — visual baselines for home, catalog, editor in `artifacts/rea/visual/` — scenario `after_each_step: screenshot` at 1440×900; PNG + sha256. Note: Clerk's header button may not have rendered yet when the editor step fires, so that corner can vary run to run

> **🚦 GATE 1:**
> ```powershell
> docker compose -f deploy/docker-compose.yml --env-file deploy/.env --profile app up -d --build
> docker compose -f deploy/docker-compose.yml --env-file deploy/.env run --rm api --migrate
> docker compose -f deploy/docker-compose.yml --env-file deploy/.env run --rm api --seed
> ```
> - [ ] http://codebench.localhost shows the site; "Start free" opens the app
> - [ ] http://app.codebench.localhost — Clerk sign-in works and redirects back
> - [ ] A problem shows statement + starter code in the CodeBench design (light + dark)
> - [ ] http://api.codebench.localhost/health healthy
> - [ ] `dotnet test` green; `check-rules.ps1` passes with **no KD-01 baseline**
> - [ ] `rea-audit.ps1` — RA-01..07 and RA-09 ok
>
> ✅ *Self-check:* RA-07 answers "is there hidden test data in any response on the editor page?" with
> evidence — read its JSON, don't just trust the exit code.

---

## Phase 2 — Algorithms Grading Pipeline  ·  plan §2 · guide 02 §3–7 · 03 · 09

### 2.1 Entities
- [x] **2.1.1** `Submission` with guarded, idempotent `Create`/`MarkRunning`/`MarkGraded`/`MarkFailed` — `Features/Submissions/`: `SubmissionKind`, `SubmissionStatus`, `Verdict` (text), `SubmissionErrors` (`NotFound`, `AlreadyFinal` 409), Created/Graded/Failed events; Submit needs a user, version ≥ 1, code ≤ 64 000; first verdict wins, late "running" never regresses; 15 unit tests
- [x] **2.1.2** `SubmissionTestResult` — key (submission_id, test_name), cascade from submission, `details_json` jsonb, message ≤ 2 000; `IsHidden` from the API's own TestCase, never the worker
- [x] **2.1.3** `OutboxMessage` in `Messaging/`, partial index on unprocessed rows — `Create<T>(subject, payload, at)` → camelCase jsonb (worker-readable, round-trip tested with `GradeRequested`); `MarkProcessed` idempotent, `RecordFailure` keeps the row for retry; `ix_outbox_messages_unprocessed (occurred_at) WHERE processed_at IS NULL`
- [x] **2.1.4** `UserProblemProgress` (`BestVerdict`, `Attempts`, `SolvedAt`) — `Features/Progress/`, composite key; rank Accepted > BudgetExceeded > WrongAnswer > Timeout > CompileError; InternalError isn't an attempt; first Accepted sets `SolvedAt` once + `ProblemSolvedDomainEvent`
- [x] **2.1.5** Index `submissions (user_id, created_at DESC)`; migration `Phase2_Submissions_Outbox` — additive only (4 tables); 7 check constraints; Restrict FKs on history, Cascade for results; 10 Postgres integration tests (round trips, every constraint, cascade/restrict, both indexes via pg_indexes)

### 2.2 Slices
- [x] **2.2.1** `Submissions/CreateRun` — visible tests, anonymous for free problems — `POST /runs` `AllowAnonymous`; free: anyone (anonymous run has no owner, signed-in run is owned); non-free: anonymous → 401 `Submissions.SignInRequired`, no Pro/staff → 404 (shared `ProblemAccess` rule with `GetProblem`); `jobs.runs.created`, `IncludeHidden=false`
- [x] **2.2.2** `Submissions/CreateSubmission` — all tests, ≤ 2 in flight — `HasPermission(submissions:create)` (disabled → 403); Pending+Running Submits counted per user (Runs, finished and other users' don't count) → 409 `Submissions.TooManyInFlight`; `jobs.submissions.created`, `IncludeHidden=true`
- [x] **2.2.3** Both: submission + outbox row in one `SaveChangesAsync`, `WithIdempotency`, 202 Accepted — `GradingJob.For(submission, target, at)` derives subject + hidden flag from the kind and refuses a version mismatch; grader name kebab-case (`GraderKindExtensions.ToWireName`, = problem.yaml / worker image keys); `Location: /submissions/{id}`; validators (problem id, code not blank, ≤ 64 000); reused `Idempotency-Key` → 409 (integration-tested)
- [x] **2.2.4** Rate-limit policies `submissions` (per user) and `anonymous-runs` (per IP) — `RateLimiting:Submissions` 10/min per user, `RateLimiting:AnonymousRuns` 5/min per IP, signed-in runs per user (`RateLimiting:Runs` 20/min); partitions use the Clerk `sub` (was `Identity.Name`, unset for Clerk tokens); `UseForwardedHeaders` (X-Forwarded-For, last hop, private/loopback proxies only) so per-IP sees the client behind Traefik; 429 integration-tested
- [x] **2.2.5** `Submissions/GetSubmission` — owner only, hidden results redacted — `AllowAnonymous` + handler ownership: owned → owner with `submissions:read-own` else 404 (EP-07); unowned run → by id; hidden tests: name, pass/fail, timings, fixed "Hidden test failed."; worker message/details never selected (QY-04, raw-JSON test, probe-tested); results in `TestCase.Order`; code not echoed
- [x] **2.2.6** `Submissions/GetMySubmissions` — PagedList — `HasPermission(submissions:read-own)`; caller's Runs + Submits newest first, `?problemId=` filter, page ≥ 1, pageSize 1–100 (default 20); `SubmissionSummary` with problem slug + title

### 2.3 NATS JetStream
- [x] **2.3.1** `NATS.Net`; one `NatsClient` singleton per process — API (`codebench-api`) and Worker (`codebench-worker`) each register one `NatsClient`; `INatsConnection` (health), `INatsJSContext` and `INatsObjContext` are derived from it, so each process holds one connection; lazy connect (NATS down ≠ API down). API names checked against NATS.Net 3.4.1 (XML docs + compiler): the guide's `CreateJetStreamContext` / `CreateOrUpdateStreamAsync` / `StreamConfig` hold
- [x] **2.3.2** Streams `JOBS` (`jobs.>`, work-queue, 1 h) and `RESULTS` (`results.>`) created idempotently — `Messaging/JetStreamSetup` (hosted, create-or-update, background retry 1 s → 30 s backoff); file storage; duplicate window 10 min (MQ-02); names in `Contracts` (`Streams`, `Consumers`, `Buckets`); unit test: every `Subjects` constant captured by exactly one stream (probe-tested)
- [x] **2.3.3** Object store `problem-bundles` created — `Buckets.ProblemBundleKey(slug, version)` = `{slug}/v{version}`; 4 integration tests on real NATS: hosted setup creates streams + bucket (probe: fails without the hosted service), re-running is idempotent, a repeated `Msg-Id` is acked as duplicate

### 2.4 Problem bundles
- [x] **2.4.1** `ProblemBundlePublisher` writes `{slug}/v{version}`, never overwrites — `Messaging/ProblemBundlePublisher` (scoped): builds the `Contracts.ProblemBundle` (signature, all tests incl. hidden in problem order, limits, schema, seedSql, model, planRules, metrics; grader + compare as wire names; **no reference solution**), camelCase JSON; `GetInfoAsync` first, `PutAsync` only when absent; creates the bucket itself (works in `--seed`, where hosted services don't run); drafts refused
- [x] **2.4.2** Seeder (and later Publish) writes bundles; existing problems back-filled — `ProblemSeeder` writes bundles for every non-draft problem after inserting (non-fatal: NATS failure is logged, `SeedResult.BundlesWritten = null`); `ProblemBundleBackfill` hosted service back-fills at API start with `StartupRetry` (shared with `JetStreamSetup`); 3 unit + 5 integration tests (seeded bundle incl. hidden tests, never-overwrite, back-fill on demand + at start, draft refused), each probe-tested

### 2.5 Outbox publisher
- [x] **2.5.1** `OutboxPublisher` — `FOR UPDATE SKIP LOCKED` in one transaction, 500 ms tick — `Messaging/OutboxPublisher` (AR-07, not `BackgroundJobs/`): explicit transaction around claim (`LIMIT 50`, oldest first, partial index) + save; full batch → next batch at once; nothing gets through → backoff 1 s … 30 s; `Outbox:Enabled` (default true) switches the loop off
- [x] **2.5.2** `MsgId = outbox id`; errors stored on the row; time from `IDateTimeProvider` — each publish time-boxed (5 s), `ack.EnsureSuccess()` (duplicate ack = success); a failing row gets `Error` and the batch carries on, 3 failures in a row = NATS down → stop early; 6 unit (cadence) + 4 integration tests (Msg-Id header + `ProcessedAt`, error stored + carry on, SKIP LOCKED skips a held row, background loop), each probe-tested

### 2.6 Results consumer
- [x] **2.6.1** `GradeResultConsumer` on durable `api-results`; idempotent (already final → ack) — `Messaging/GradeResultConsumer` (hosted): create-or-update the durable (`results.graded`, explicit ack, AckWait 30 s, MaxDeliver 5), consume, per message a fresh scope; ack **after** saving; failure → nak with `AckOpts.NakDelay` 1 s → 30 s; malformed → terminated; poison logged at MaxDeliver; connection loss → re-setup with backoff
- [x] **2.6.2** Writes test results, updates `UserProblemProgress`, invalidates `progress:{userId}`, then acks — `Messaging/GradeResultRecorder` (scoped): verdict + `SubmissionTestResult` rows + progress in **one** `SaveChangesAsync`, then `ProgressCacheKeys.ForUser`; `IsHidden` from the API's test cases (unknown name → hidden); unknown verdict → Failed; worker output sanitized; Submits only count as attempts; 21 unit + 3 integration tests (end to end via `POST /submissions` + published result, redelivery, malformed message), probe-tested

### 2.7 Sandbox.Runner
- [x] **2.7.1** Stdin reader (bundle + code), 64 KB code cap — `Harness/RunnerHost`: one `Contracts.SandboxRunRequest` from stdin (16 MB cap), code > 64 KB → `CompileError`; dispatch on grader kind (unknown → `InternalError`, reason on stderr)
- [x] **2.7.2** Roslyn compile with reference allow-list; `CompileError` diagnostics with line/column — `Compilation/SubmissionCompiler` (Roslyn 5.0.0, Release, no `unsafe`, SDK implicit usings), `AllowedReferences` (CoreLib, Runtime, Collections, Linq, Memory, Console, Regex, Numerics — from the runtime's TPA list, framework copy preferred); `(line,col): error CSxxxx: …`, capped at 25
- [x] **2.7.3** Collectible `AssemblyLoadContext`; `Solution` + method located from `Signature` — `SubmissionLoadContext`; `SolutionMethod` parses the signature with Roslyn, finds `public class Solution` + method by name/arity (learner-facing errors for missing/ambiguous/no ctor); `MethodInvoker`, fresh instance per invocation
- [x] **2.7.4** Arg binding (`System.Text.Json`) + compare modes `exact`/`unordered`/`unorderedNested`/`approx` — `Tests/ArgumentBinder` (fresh args per invocation: in-place sorts can't leak between runs), `Tests/ResultComparer` (multiset by canonical JSON: 50k intervals in O(n); approx 1e-6 abs/rel)
- [x] **2.7.5** Generators `randomInts`/`randomStrings`/`randomIntervals`/`sortedInts` (seeded) + `$ref: reference` — SplitMix64 `DeterministicRandom` (reference vector tested); `$ref` expectations from the reference solution, compiled + run in its own collectible context and **unloaded before** the submission is compiled; bundle now carries `ReferenceSolution` only for `$ref` problems
- [x] **2.7.6** Measurement: warm-up + median of 7, `GetAllocatedBytesForCurrentThread`, single thread — `Graders/Algorithms/Measurement` (GC settled before each run, target + args built outside the window, median time and bytes); `AlgorithmsGrader` budgets → `BudgetExceeded`, wrong/exception → `WrongAnswer` (wins), messages `Expected X but got Y` + details
- [x] **2.7.7** Nonce-delimited JSON output — `Contracts.RunnerProtocol`: nonce line first, exactly one BEGIN/JSON/END block; nonce only in a local; `Console` silenced during user code, block written to the raw stdout captured at start (forgery test probe-tested); real-process run verified
- [x] **2.7.8** Unit tests: every compare mode; each generator deterministic — new `tests/Sandbox.Runner.UnitTests` (93 tests) incl. end-to-end on the 4 seed problems with bundles built by the API's own seeder + `ProblemBundlePublisher` (reference Accepted, starter → WrongAnswer, copying input → BudgetExceeded, Run = visible only)

### 2.8 Algorithms sandbox image
- [x] **2.8.1** `sandbox-images/algorithms.Dockerfile` — non-root 10001, `/tmp` workdir, no problems baked in — chiseled `runtime:10.0-noble-chiseled` (no shell: verified), runner published ReadyToRun per `TARGETARCH`, `ENTRYPOINT … --grader algorithms` (runner now refuses other kinds → `InternalError`), env `DOTNET_TieredPGO=0`, invariant globalization, `DOTNET_EnableDiagnostics=0`; 125 MB, 0 problem/yaml files (export listed); CI `compose-build` builds it
- [x] **2.8.2** Image loaded into `sandbox-daemon` (`docker save | … docker load`) — compose: daemon also listens on its in-container Unix socket (the plan's `exec sandbox-daemon docker load` needed it); `scripts/load-sandbox-image.ps1`; verified **inside the daemon** with the SB-01 flags (`--network none --read-only --tmpfs /tmp --cap-drop ALL --security-opt no-new-privileges --pids-limit 64 --memory 256m --cpus 1 --user 10001`): reference → Accepted, copying → BudgetExceeded, reflected `TcpClient` → "Network is unreachable"; ~1.1–1.4 s per submission

### 2.9 Worker
- [x] **2.9.1** `Docker.DotNet`; `DockerClient` on `DOCKER_HOST` (never the host socket) — `Docker.DotNet.Enhanced` 4.2.0 (maintained fork, same API; = Testcontainers' version); `DockerClientBuilder().WithEndpoint(DOCKER_HOST)`; missing `DOCKER_HOST` fails start-up (verified with the built worker image)
- [x] **2.9.2** `SandboxOptions` (Images, Runtime, MaxParallel, Registry) bound from config — + PidsLimit 64, Cpus 1, TmpfsMb 64; validated on start (SC-06); `appsettings.Development.json` (DOCKER_HOST 127.0.0.1:2375, `:dev` image) + launch profile; dev compose override points the worker at the local image
- [x] **2.9.3** `BundleCache` reads object store, caches by key — `Messaging/BundleCache`: no expiry (keys immutable, MQ-06), shared load per key, failures not cached (retry next job), bounded 256
- [x] **2.9.4** `SandboxRunner` — every SB-01 flag in static `CreateParameters` (unit-tested flag by flag): `NetworkMode none` + `NetworkDisabled`, `ReadonlyRootfs`, `/tmp` tmpfs `rw,noexec,nosuid,nodev,size=64m`, `CapDrop ALL`, `no-new-privileges`, user `10001:10001`, `PidsLimit`, `Memory == MemorySwap`, `NanoCPUs`, `Runtime`, label `codebench.submission`
- [x] **2.9.5** Stdin write → start → wait with `CancelAfter` → kill → Timeout verdict — attach before start, write `SandboxRunRequest`, `CloseWrite`; real container: `while(true)` with a 4 s clock → Timeout and removed; OOM kill → BudgetExceeded (128 MB hog)
- [x] **2.9.6** Stdout capped at 1 MB, nonce block parsed + schema-validated, else `InternalError` — `Sandbox/RunnerOutput` (nonce from line 1, exactly one block, verdict/tests validated; keeps draining past the cap so a flood can't block the container); 9 parser unit tests incl. forged block
- [x] **2.9.7** Container force-removed in `finally` — `RemoveContainerAsync(Force)` with no cancellation token; probe-tested (no removal → test fails)
- [x] **2.9.8** `SubmissionConsumer` — durable `graders` (`FilterSubjects` runs + submissions, explicit ack, AckWait 2 min), `MaxAckPending = MaxParallel` parallel jobs, `MaxDeliver = 3`; publish `GradeCompleted` (`MsgId graded-{id}`) then ack; infra failure → nak 5 s/10 s, last delivery → InternalError; malformed → terminate; end-to-end test on Testcontainers NATS + real sandbox
- [x] **2.9.9** `SandboxJanitor` — removes labelled containers older than 5 min (every minute); real-engine test with a shifted clock (stale removed, fresh and unlabelled kept)
- [x] **2.9.10** Images pulled at start-up (GHCR credentials for private images) — `Sandbox/ImagePuller` (registry host from the image name, `AuthConfig` when credentials set; a failed pull is fine if the image is present locally, else retried)

### 2.10 Hostile-submission suite
- [x] **2.10.1** Cases: network, infinite loop, 2 GB allocation, process spawning, `/etc`+`/opt` writes, fake result JSON, correct solution — each with `expected.json` — 11 cases in `tests/hostile-submissions/` (+ raw socket, thread bomb, exec from `/tmp`); network/process cases bypass the compile allow-list by reflection; `expected.json` = verdicts + message fragment + limits + time bound; README documents format and controls
- [x] **2.10.2** `scripts/test-sandbox.sh` runs them with the worker's exact flags — via the worker's own `SandboxRunner` (`Worker.IntegrationTests/Sandbox/HostileSubmissionsTests`, worker `appsettings.json` + `Sandbox__*` overrides, image swapped only); also fails on leftover containers; part of plain `dotnet test`/CI too; `check-rules.ps1` SB-06 guards the required set
- [x] **2.10.3** All verdicts match — 11/11 on Docker Desktop (runc); probe-tested: pids limit lifted → thread-bomb + process-spawning fail; network on + `/tmp` exec → both network cases + exec-from-tmp fail

### 2.11 UI
- [x] **2.11.1** 🎨 Results-panel wireframe in `docs/design/wireframes/` — `results.md`: anatomy, every state (idle, sending, queued, running, compile error, graded, timeout/budget with no rows, failed/internal, rejected 409/429/400, 401 Run, polling error), signed-out Submit flow, keyboard
- [x] **2.11.2** `useSubmitCode` with fresh `Idempotency-Key`; buttons disabled while pending; Ctrl/Cmd+Enter — `features/submissions/useSubmission.ts` + `useGrading.ts` (latest of Run/Submit by `submittedAt`, no mirrored state); disabled while sending **and** while the result is in flight; Ctrl/Cmd+Enter = Run, +Shift = Submit (Monaco commands inside the editor, document listener elsewhere, `aria-keyshortcuts`)
- [x] **2.11.3** `useSubmissionResult` polls 750 ms until Graded/Failed — `refetchInterval` stops on `graded`/`failed`; zod-parsed `SubmissionResult`
- [x] **2.11.4** Results panel: `VerdictBadge`, name, pass/fail, µs, bytes, `BudgetBar`, `aria-live` — `ResultsPanel` + `TestResultRow`: failing rows first, `n/m passed · median µs`, BudgetBar per budget in `details`, hidden rows name/✓✗/timings/"Hidden test failed." only; `role="status"` live line; collapsible
- [x] **2.11.5** Compiler errors as Monaco markers — `parseDiagnostics` (`(line,col): error CSxxxx: …`), `setModelMarkers` in `CodeEditor`; each diagnostic is a button that moves the cursor there
- [x] **2.11.6** Signed-out Submit → sign-in → resubmit from `sessionStorage` — `pendingSubmit.ts` (`codebench:pending-submit` = `{slug, code}`), `/sign-in?redirect_url=/problems/{slug}`, taken + submitted once on return (other problem's entry untouched); 401 on a non-free Run offers the same sign-in

### 2.12 Tests
- [x] **2.12.1** Testcontainers NATS (`nats:2 -js`) added to the integration factory — there since 1.7 (`NatsBuilder` starts `--jetstream`); now asserted: `JetStreamSetupTests.TestServer_Should_HaveJetStreamEnabled_When_TheFactoryStarts` (account info, not just "streams happen to exist")
- [x] **2.12.2** `POST /submissions` writes submission + outbox row; publisher emits on `jobs.submissions.created` — row: `CreateSubmissionTests`/`CreateRunTests`; the real hop end to end: `Messaging/GradingPipelineTests` (POST → outbox row unprocessed → `OutboxPublisher` → job taken off JOBS by `Msg-Id` = outbox id, payload = the expected `GradeRequested`; Runs on `jobs.runs.created` with `IncludeHidden=false`)
- [x] **2.12.3** Fake `GradeCompleted` grades the submission and updates progress (twice = idempotent) — `GradeResultConsumerTests` (graded + progress, redacted hidden JSON; second result changes nothing; malformed doesn't block); `GradingPipelineTests` answers the *real* job as the worker would (`graded-{id}`) → Accepted, progress solved; a Run leaves progress alone
- [x] **2.12.4** Third in-flight → 409 `Submissions.TooManyInFlight` (api-contract; the plan said 400); foreign submission → 404; anonymous Run on non-free → 401 — `CreateSubmissionTests` (+ race test), `GetSubmissionTests`, `CreateRunTests` (with `WWW-Authenticate: Bearer`). Arch: `BoundaryTests` now also reads the Worker's restore graph (`obj/project.assets.json`: no Npgsql/EF/Web.Api even transitively) and allows only `ConnectionStrings:Nats` in its appsettings — both probe-tested

### 2.13 🔍 REA audits
- [x] **2.13.1** RA-01 full — `dotnet publish` Worker: no Npgsql/EF/Web.Api in refs or `deps.json`; config keys only `ConnectionStrings:Nats`, `Sandbox:*`, `OTEL_*`, `DOCKER_HOST` — `rea-audit.ps1 -Build` publishes like `src/Worker/Dockerfile` to `artifacts/publish/worker`; checks IL refs, `deps.json`, every shipped DLL, ldstr literals (env-style ⊆ DOCKER_HOST/OTEL_*, key paths ⊆ ConnectionStrings:Nats/Sandbox:, no other component's config names) and the shipped appsettings keys. Found: Nats, Sandbox, DOCKER_HOST. Probe: planted `Npgsql.dll` + `ConnectionStrings:Database` → FAIL
- [x] **2.13.2** RA-03 full — Runner DLL copied out of the algorithms image: refs ⊆ `System.*`, Contracts, `Microsoft.CodeAnalysis*` — `docker create` + `docker cp /opt/runner` (nothing runs): 11 refs, 30 DLLs all CodeBench/Roslyn; whole-image listing (`docker export | tar -t`, 359 files) has no problems/YAML (ADR 0005). Probe: image with `/opt/problems/…/problem.yaml` → FAIL
- [x] **2.13.3** RA-07 ext. — own-app Run scenario: hidden results expose name/passed/timings/generic message only — REA browser scenario on the live stack: editor → Run (starter) → graded result list; every captured `/runs` + `/submissions/{id}` body: only the visible tests, allowed fields only, no hidden fragments/`$gen`/`$ref`/code; any hidden row must be generic (Submit path: covered by `GradeResultConsumerTests` — signed-in Clerk flows aren't scriptable here). Result: WrongAnswer, 3 visible tests, 4 polls. Probe: sandbox-daemon stopped → FAIL (no vacuous pass)

> **🚦 GATE 2:** `--profile app --profile grading` up, image loaded:
> - [x] Reference solution of `sum-of-evens` → Accepted with per-test µs and bytes (2026-12-12, anonymous Run on the live stack: 3/3, 5–6 µs, 24 B; the budgeted hidden test needs a signed-in Submit)
> - [ ] LINQ solution fails the 1 KB allocation budget; `while(true)` → Timeout — `while(true)` → Timeout ✅ (live Run); LINQ: the 1 KB budget is on the hidden 200k test → needs a **signed-in Submit** in the browser (manual)
> - [x] Hostile suite passes (11/11 via the worker's `SandboxRunner`, 2.10 + PR #43; runs in every `dotnet test`)
> - [x] `docker compose … exec sandbox-daemon docker ps -a` — no leftover containers (2026-12-12, after the runs above)
> - [x] `dotnet test` green; `check-rules.ps1` (SB-01 active) and `rea-audit.ps1` pass (2026-12-12: 711 tests; RA-01..07 + RA-09 ok on the live stack)
>
> ✅ *Self-check:* kill the worker mid-run, restart it — does the submission still complete (redelivery),
> and does the janitor clean the orphaned container?

---

## Phase 3 — CI/CD  ·  plan §3 · guide 06

### 3.1 ci.yml
- [x] **3.1.1** dotnet job green on a PR (build, unit, integration via Testcontainers, architecture) — since 1.10, extended in Phase 2 (format check, sandbox image for Worker.IntegrationTests); green on PR #44 (2026-12-12)
- [x] **3.1.2** frontend matrix (web, marketing): lint, test, build — since 1.10 (+ `astro check`, marketing `verify-dist`); green on PR #44
- [x] **3.1.3** `check-rules.ps1` step — own `rules` job (`shell: pwsh`, no build); the script made path-separator agnostic first: under Linux pwsh four checks failed falsely and NM-02 / NM-10 (API tests) passed **vacuously**. Verified in a Linux pwsh container (all pass; planted namespace / test-placement / `fetch` violations FAIL) and on Windows PowerShell 5.1

### 3.2 images.yml
- [x] **3.2.1** api, worker, web, marketing pushed as `:<sha>` and `:latest` — verified 2026-12-13 on the first `main` run after PR #45 (`7db1f1e`): four `:<sha>` pushes, then `promote-latest` re-tagged all four `:latest` to the same commit — `.github/workflows/images.yml` written (matrix of 4, same build contexts/args as compose; web + marketing built locally with exactly those flags; `actionlint` clean). Open until the first run on `main`: a `workflow_run` trigger only fires once the file is on the default branch
- [x] **3.2.2** Lowercase owner; GHA cache; gated on green CI — `${GITHUB_REPOSITORY_OWNER,,}`; `cache-from/to: type=gha` per image scope; `on: workflow_run` of `ci` for pushes to `main` with `conclusion == success`, building the exact `head_sha` CI tested; manual `workflow_dispatch` pushes `:<sha>` only (+ `:latest` on main)

### 3.3 sandbox-images.yml
- [x] **3.3.1** Builds on Runner/Contracts/sandbox-images changes — `.github/workflows/sandbox-images.yml`, `push` (main) + `pull_request` path filters: Runner, Contracts, `sandbox-images/`, plus what changes the verdicts (`tests/hostile-submissions/`, `src/Worker/Sandbox/`, `tests/Worker.IntegrationTests/`, `scripts/test-sandbox.sh`); matrix `kind: [algorithms]` (+ database in Phase 5); GHA cache; `actionlint` clean
- [x] **3.3.2** Runs the hostile suite before push; pushes only on `main` — build with `load: true` → `scripts/test-sandbox.sh` (11 cases through the worker's `SandboxRunner`) → on a push to main the **tested** image is tagged (not rebuilt) `:<sha>` + `:latest` and pushed, lowercase owner. Build + suite steps dry-run locally: 11/11. New `SANDBOX_TAG` (compose + `.env.example`) — the app `TAG` may have no sandbox image

### 3.4 e2e.yml
- [x] **3.4.1** `deploy/.env.ci` committed (no secrets); `CLERK_TEST_*` and `E2E_POSTGRES_PASSWORD` as Actions secrets — `.env.ci` committed with `e2e-throwaway-…` values (own project `codebench-e2e`, local image names, `TAG`/`SANDBOX_TAG=e2e`); SC-01 now checks it (probe: a real-looking password / `sk_` key → FAIL). Clerk's publishable key + issuer are **public**, so repository **variables** `E2E_CLERK_PUBLISHABLE_KEY` / `E2E_CLERK_ISSUER` (the job fails with instructions if unset); no Postgres secret needed — the database never leaves the runner. ⚠ set the two variables before the first nightly run
- [x] **3.4.2** Playwright smoke: free problem → Run → result row — `e2e/` (Playwright 1.66, Chromium): catalog → Sum of Evens → Monaco → Run → status "Wrong answer" + result rows, no hidden rows. Whole workflow dry-run locally (2026-12-12): env → sandbox image into sandbox-daemon → `up --build --wait` (all healthy, migrate exits 0) → `/health` → smoke passed (2.7 s); probe: worker stopped → FAIL after 90 s
- [x] **3.4.3** Report + compose logs uploaded on failure — always uploaded (`playwright-report`, traces/screenshots/video on failure, `compose ps` + `compose logs`), 14 days; `down -v` teardown always. Nightly 15:00 UTC + manual

### 3.5 Repository settings
- [-] **3.5.1** `main` protected: required checks + PR review — **skipped (owner's decision, 2026-12-15)**; not counted. Left in the repo, unapplied, in case it's wanted later: ruleset `.github/rulesets/main.json` (no deletion / force-push; PR required, 0 approvals — a solo maintainer can't approve their own PR — threads resolved; required checks `dotnet`, `rules`, `frontend (web)`, `frontend (marketing)`, `compose-build`; no bypass) + `scripts/apply-repo-settings.ps1` (dry run shows: ruleset missing → create; alerts/security updates off → on)
- [x] **3.5.2** Dependabot for nuget, npm, docker, github-actions — `.github/dependabot.yml` already had nuget, github-actions, docker (4 dirs), npm (web, marketing); added `sandbox-images/` (docker), `docker-compose` for `deploy/` (postgres majors held back: data dirs need pg_upgrade) and npm `e2e/`. Dependabot **security** updates + alerts are a repo setting → `apply-repo-settings.ps1`
- [x] **3.5.3** Secret scanning + push protection on (verified 2026-11-18)
- [x] **3.5.4** Third-party actions pinned to versions (or SHAs) — `docker/setup-buildx-action@8d2750c…  # v3.12.0`, `docker/login-action@c94ce9f…  # v3.7.0`, `docker/build-push-action@10e90e3…  # v6.19.2` (newest release of the major in use; resolved via the GitHub API); `actions/*` on major tags; new rule XC-08 in `check-rules.ps1` (probe: an unpinned `docker/login-action@v3` → FAIL; `actions/*` and `./local` allowed)

### 3.6 Deploy & rollback
- [x] **3.6.1** `deploy/update.sh` (+ `update.ps1`): pull → migrate → up → prune — both scripts: optional GHCR login (piped, never echoed), sandbox image reachability check, pull, `run --rm api-migrate` as its own gate, `up -d --remove-orphans --wait`, `/health`, `image prune -f` (dangling only), `deploy/deploy-history.log` (git-ignored) with the resolved revision; `<sha>` / `--previous` / `--sandbox-tag` / `--dry-run`. Verified: `bash -n` + PowerShell parser, dry runs (latest, pinned SHA, short SHA rejected, `--previous` from a planted history)
- [x] **3.6.2** GHCR login with `read:packages` PAT on your machine — classic PAT, scope **only** `read:packages`, expires 2027-03-13, in `deploy/.env` (`GHCR_USERNAME`/`GHCR_READ_TOKEN`, also the worker's registry credentials). Verified 2026-12-13 without printing it: GitHub reports scopes `read:packages`, owner archerzou; with it the private `codebench-sandbox-algorithms:latest` manifest → 200 (anonymous → 404), `codebench-api:latest` → 200
- [x] **3.6.3** Rollback with `update.sh <previous-sha>` tested once — 2026-12-13 on this machine: second image set `bbc5615` built by a manual `images` run on the PR #46 branch (no `:latest` change); `update.ps1 -Tag 7db1f1e` → `-Tag bbc5615` (api/worker/web/marketing on bbc5615, `/health` 200, anonymous Run graded **Accepted**) → `update.ps1 -Previous` → all four containers back on `7db1f1e`, all services up, `/health` 200, Run Accepted; `update.sh` (latest) also deployed for real. No migrations between the two SHAs. Found and fixed on the way: PowerShell `docker login` was **denied** (UTF-8 BOM in stdin) and the history recorded `revision=unknown` (quotes stripped from a native argument)

### 3.7 🔍 `rea-audit` CI job
- [x] **3.7.1** Job after publish/build (ubuntu, Node 24, pinned `rea-agents`) runs `rea-audit.ps1 -Ci`; uploads `artifacts/rea/`; fails on `FAIL` — `ci.yml` job `rea-audit` (REA 6.7.0, sandbox image built for RA-03, `-Build -Ci -SkipLive`; artifact `rea-audit` incl. `summary.md` + `drift-inputs/`, 30 days). `rea-audit.ps1` made cross-platform first (forward-slash paths, `cmd`→`sh` pipelines, Linux Chromium lookup). Verified 2026-12-14 by running the job's steps in a Linux .NET 10 SDK container (pwsh 7.6, Node 24): build + both npm builds + RA-01..06 all ok; probe: missing sandbox image with `-Ci` → FAIL, exit 1
- [x] **3.7.2** RA-08 drift vs last `main` artifact (`compare-managed-members`, `compare-application-versions`) in the step summary — PRs download the last green main `ci` run's `rea-audit` artifact; `-DriftBaseline` compares Web.Api / Worker (publish) / Runner (from the image) DLLs and the full RA-05 web graph; table appended to `$GITHUB_STEP_SUMMARY`; informational. Tested on Windows and Linux with a crafted baseline (Debug vs Release API: +880 −257 ~1912 members; web graph ~1 node; identical DLL → byte-identical)
- [x] **3.7.3** RA-09 visual diff on PRs touching `apps/**`, images attached — `.github/workflows/rea-visual.yml` (PRs + main pushes on `apps/**`, `docs/design/**`): stack up as e2e, `-Ci -OnlyLive -VisualBaseline <last green main run>` → RA-07 + RA-09, `compare-web-screenshots --channelThreshold 8` per page, PNGs + diff JSON + compose logs in artifact `rea-visual`. Tested locally against the deployed stack (home identical 0 %, catalog vs a different page 33 %, missing baseline reported). ⚠ runs in CI only once the `E2E_CLERK_*` repository variables are set (otherwise a notice)

> **🚦 GATE 3:** PR → CI green incl. `rea-audit` artifact; merge → four images in GHCR tagged by SHA;
> `update.sh` deploys; rollback to the previous SHA works.
---

## Phase 3A — Admin Console  ·  plan §3A · guide 09

### 3A.1 Route group
- [ ] **3A.1.1** `/admin` group with `admin:access`, `Tags.Admin`; slices in `Features/Admin/`

### 3A.2 Problems
- [ ] **3A.2.1** `ListProblems`, `GetProblemForEdit` (hidden tests + reference, admin only)
- [ ] **3A.2.2** `CreateProblem` (Draft), `UpdateProblem` with `If-Match` → 409 on stale `xmin`
- [ ] **3A.2.3** Editing a Published problem edits a draft copy
- [ ] **3A.2.4** `DeleteProblem` (Drafts only), `ArchiveProblem`

### 3A.3 Tests
- [ ] **3A.3.1** `CreateTestCase`, `UpdateTestCase`, `DeleteTestCase`, `ReorderTestCases`

### 3A.4 Validate → Publish
- [ ] **3A.4.1** `ValidateProblem` runs the reference through the real worker; returns measured time/allocations
- [ ] **3A.4.2** `PublishProblem` refuses without a passing validation (409)
- [ ] **3A.4.3** Publish: `Version++`, bundle `{slug}/v{n}`, Published, `problems:*` invalidated, audited

### 3A.5 Import / export
- [ ] **3A.5.1** `ImportProblemYaml` / `ExportProblemYaml` (same shape as `problems/`)

### 3A.6 Users, submissions, audit, stats
- [ ] **3A.6.1** `ListUsers`, `ChangeUserRole` (invalidates permissions cache), `DisableUser`
- [ ] **3A.6.2** `ListAllSubmissions`, `GetAnySubmission`, `RegradeSubmission`
- [ ] **3A.6.3** `AuditLog` entity + `SaveChangesInterceptor` (Problem, TestCase, User.Role; before/after JSON)
- [ ] **3A.6.4** `ListAuditLog`; `GetAdminStats` (SQL, cached 60 s, pending jobs from consumer info)

### 3A.7 Demo data
- [ ] **3A.7.1** `DemoDataSeeder` — ana, ben, chen with realistic activity; refuses outside Development

### 3A.8 Admin UI
- [ ] **3A.8.1** 🎨 Wireframes: dashboard, problems table, problem editor (`docs/design/wireframes/admin-*`)
- [ ] **3A.8.2** Lazy `/admin` behind `RequirePermission`; Admin link from `/me`
- [ ] **3A.8.3** Dashboard (stat cards, submissions/day, verdict mix, hardest problems)
- [ ] **3A.8.4** Problems table (search, filters, status, version, actions, import)
- [ ] **3A.8.5** Problem editor tabs: Details · Statement · Code · Tests grid · Rules · Preview; Save · Validate · Publish
- [ ] **3A.8.6** Users, Submissions, Audit log pages

### 3A.9 Tests  ·  guide 09 "Tests for the admin side"
- [ ] **3A.9.1** Learner 403 on every `/admin/*`; author edits but can't publish; admin publishes
- [ ] **3A.9.2** Publish without validation → 409; stale `If-Match` → 409
- [ ] **3A.9.3** `GET /problems/{slug}` never contains hidden tests or reference (asserted on JSON)
- [ ] **3A.9.4** Publishing writes `{slug}/v{n}` to the object store (Testcontainers NATS)
- [ ] **3A.9.5** E2E: admin creates → adds test → validates → publishes; learner solves

### 3A.10 🔍 REA audits
- [ ] **3A.10.1** RA-05 ext. — admin code only in lazy chunks; learner entry chunk has no `/admin` routes
- [ ] **3A.10.2** RA-07 ext. — learner scenario never requests `/admin/*`; hidden data only on admin routes

> **🚦 GATE 3A:** all 3A.9 tests green; 3A.10 ok; a new problem goes live without rebuilding any image; an
> in-flight submission still grades against the version it was submitted for.

---

## Phase 4 — Observability & Hardening  ·  plan §4 · guide 03 checklist · 05 · 07 §4

### 4.1 Tracing
- [ ] **4.1.1** `traceparent` in NATS headers on publish (outbox, worker); restored on consume
- [ ] **4.1.2** One trace spans API → NATS → worker → result in Tempo

### 4.2 Dashboards & alerts
- [ ] **4.2.1** Submissions/min, grading latency p50/p95, verdict mix
- [ ] **4.2.2** `JOBS` queue depth, sandbox failures
- [ ] **4.2.3** DinD volume disk usage alert
- [ ] **4.2.4** Decision recorded: keep `otel-lgtm` or split services (KD-04)

### 4.3 Sandbox hardening checklist (guide 03)
- [ ] **4.3.1** All container flags verified (SB-01); timeout enforced by worker + `finally` remove (SB-03)
- [ ] **4.3.2** Output cap + nonce + schema validation (SB-04)
- [ ] **4.3.3** Worker image: no Postgres client libs, no connection strings (RA-01 on the image)
- [ ] **4.3.4** Host socket mounted nowhere but Traefik
- [ ] **4.3.5** Per-user in-flight limit (API) + `MaxAckPending` (NATS) confirmed
- [ ] **4.3.6** gVisor (`runsc`) tried on Linux/WSL2 native engine; timings compared
- [ ] **4.3.7** Redis and NATS passwords enforced

### 4.4 🔍 Release audit gate
- [ ] **4.4.1** `rea-audit.ps1 -FromImages <sha>` runs every RA on files extracted from the GHCR images; failure blocks `update.sh` for that SHA
- [ ] **4.4.2** RA-08 diff between previous and new release SHA recorded in the release notes

### 4.5 Backups
- [ ] **4.5.1** `--profile backup` writes `./backups/*.sql.gz`
- [ ] **4.5.2** A backup restored into a scratch database end to end

> **🚦 GATE 4:** a Run produces one connected trace; dashboards populated; restored backup contains your
> problems; hardening checklist fully ticked; latest release has its audit attached.

---

## Phase 5 — Database / EF Core Grader  ·  plan §5 · guide 03 · 09 problem 5

- [ ] **5.1.1** `database.Dockerfile` + `db-entrypoint.sh`; Postgres in `/tmp/pgdata`, Unix socket only
- [ ] **5.1.2** Pre-initialised data dir baked in; tmpfs ~256 MB for database images
- [ ] **5.2.1** Harness runs bundle `schema` + `seedSql` + `ANALYZE`; builds `DbContext` from `model`
- [ ] **5.2.2** `DbCommandInterceptor` captures SQL + parameters; results compared
- [ ] **5.2.3** `EXPLAIN (FORMAT JSON)` per captured statement
- [ ] **5.3.1** Plan rules `noSeqScan`, `usesIndex`, `maxRoundTrips`; outcomes in `Details`
- [ ] **5.4.1** 🎨 UI: expandable SQL + plan summary + rule outcomes per test (wireframe first)
- [ ] **5.5.1** `customers-since` seeded; plan rule checked against the reference on seeded data
- [ ] **5.5.2** Original problem: N+1
- [ ] **5.5.3** Original problem: filter before fetch
- [ ] **5.5.4** Original problem: sargable date range
- [ ] **5.5.5** Original problems: projection, pagination
- [ ] **5.6.1** 🔍 RA-03 allow-list for the database image (+ EF Core, Npgsql) — other images unchanged

> **🚦 GATE 5:** `customers-since` reference → Accepted; in-memory filtering and N+1 both fail `one-trip`;
> SQL and plan visible in the UI; RA-03 ok for both images.

---

## Phase 6 — More Graders  ·  plan §6 · guide 03 "Other graders"

- [ ] **6.1.1** Refactoring: Roslyn metrics (complexity, nesting, method length, duplication) vs thresholds
- [ ] **6.1.2** `shipping-cost-refactor` seeded; starter fails metrics, refactor passes
- [ ] **6.2.1** Architecture: multi-file submissions compiled into separate assemblies
- [ ] **6.2.2** NetArchTest rules + one original problem
- [ ] **6.3.1** Secure coding: adversarial suites (path traversal, SQL injection)
- [ ] **6.3.2** One original secure-coding problem
- [ ] **6.4.1** Test writing: user tests vs correct implementation + planted mutants
- [ ] **6.4.2** One original test-writing problem
- [ ] **6.5.1** Hostile-suite cases added for each new image/grader
- [ ] **6.5.2** 🎨 UI renders each grader's `Details` (shared components)
- [ ] **6.5.3** 🔍 RA-03 allow-list entry per new grader image

> **🚦 GATE 6:** one problem per grader: reference → Accepted, known-bad → rejected for the right reason.

---

## Phase 7 — Product Polish  ·  plan §7 · guide 07 §7

- [ ] **7.1.1** `Progress/GetProgress` — solved, attempts, streaks, XP; cached `progress:{userId}`
- [ ] **7.1.2** 🎨 Catalog checkmarks + progress page (designed in `docs/design/` first)
- [ ] **7.2.1** Learning paths: ordered lists with prerequisites (entity + admin CRUD)
- [ ] **7.2.2** Learner view of paths
- [ ] **7.3.1** Free vs Pro tracks mapped to permissions; `GetProblem` enforces
- [ ] **7.4.1** Payment provider chosen (Paddle **or** Stripe) — ADR written
- [ ] **7.4.2** Sandbox checkout from the web app (public token only)
- [ ] **7.4.3** Signed payment webhook slice changes `User.Plan`
- [ ] **7.4.4** 🔍 RA-05 ext. — only the public payment token in the bundle
- [ ] **7.5.1** Optional: Cloudflare Tunnel + Clerk production instance on own domain

> **🚦 GATE 7:** a sandbox payment flips a user to Pro and unlocks a Pro track; progress and streaks render.

---

## Standing checks (every phase)  ·  guide 08 "Handling rules"

- [x] `.gitignore` covers `deploy/.env`, `**/.env.local`, `apps/marketing/.env`, `backups/`, `captures/`, `artifacts/`, `docs/designs/`
- [x] Only `.env.example` files committed, secrets empty
- [ ] Publishable keys only in the browser — verified by RA-05 before releases
- [ ] Worker receives no database, Clerk or payment secrets — verified by RA-01
- [ ] Test-mode keys only; live keys never leave the production machine
- [ ] A leaked key is rotated immediately and replaced everywhere
- [ ] No third-party product content (screenshots, copy, assets) in the repo or used as a reference (ADR 0006)
- [ ] REA is pointed only at CodeBench artefacts or `*.codebench.localhost`

---

## Blockers Log

| Date | Phase | Problem | Resolution |
|---|---|---|---|
| 2026-11-17 | 0 | Docker Desktop not running → integration tests not run | ✅ 2026-11-18 Docker running, `dotnet test` green |
| 2026-11-18 | 0 | `compose up`: redis can't bind 127.0.0.1:6379 (Windows WinNAT excluded range 6373–6472); host 5432 already used by a native Postgres | ✅ Dev override maps 15432 / 16379; `appsettings.Development.json` + guide 05/08 updated |
| 2026-11-18 | 0 | Traefik v3.3 docker provider fails (`Error response from daemon: ""`) — requests API 1.24, Docker Engine 29 requires ≥ 1.44 | ✅ `traefik:v3.6` in compose + guide 05 |
| 2026-11-18 | 0 | PowerShell 5.1 can't resolve `*.codebench.localhost` | Use `curl.exe -H "Host: …" http://127.0.0.1` or hosts-file entries (1.10.3) |
| 2026-11-19 | 0 | REA rejects `--token-limit` with structured output; only lists direct assembly refs | Use `--format json --filter-output`; RA-01 also scans `deps.json` |
| 2026-11-22 | 1 | Host-run API: `/health` nats Unhealthy (`can not connect uris`) with `nats://…@localhost:4222` | ✅ `localhost` → `::1` first, ports bound to 127.0.0.1, NATS.Net tries only the first address; user-secret uses `127.0.0.1`; guide 08 updated. `/health` all Healthy |
| 2026-11-22 | 1 | Docker Desktop stopped mid-session → final integration run for 1.7 not done (86 tests fail at container start, not in code) | ✅ 2026-11-22 Docker restarted; full suite green 3× in a row (296 tests) |

## Decisions Log

Record every deviation from `build_plan.md` / the guide and why — future-you will ask.

| Date | Decision | Rationale |
|---|---|---|
| 2026-11-17 | Keep `src/Web.Api` folder + `Web.Api` namespace | Guide keeps it; less churn |
| 2026-11-17 | `TryDecorate` instead of `Decorate` (KD-03) | `Decorate` throws when a handler shape has no implementations |
| 2026-11-17 | Migrations marked `generated_code` (KD-05) | Tool output fails IDE0161 under analyzer-strict |
| 2026-11-17 | Compose profiles `app` / `grading` / `backup` | `up` works while the project is built phase by phase |
| 2026-11-17 | Single `otel-lgtm` container (KD-04) | Template's stack; split later if needed |
| 2026-11-17 | Guide 09 wins over 00/02/03: DB source of truth, bundles via NATS (ADR 0005) | Admin edits without image rebuilds |
| 2026-11-18 | YAML lives in `problems/` (not `seed/problems/`); seed data only | User preference; DB owns content after seeding |
| 2026-11-18 | `IDateTimeProvider` (template) instead of guide's `TimeProvider` (KD-02) | One time abstraction across the codebase |
| 2026-11-18 | Webhook logic in a handler, not the endpoint (EP-03) | Guide 02 snippet is illustrative; keeps endpoints thin |
| 2026-11-18 | Dev host ports Postgres **15432**, Redis **16379** (container ports unchanged) | Avoid native Postgres on 5432 and Windows' reserved 6373–6472 range |
| 2026-11-18 | `traefik:v3.6` instead of `v3.3` | Docker Engine 29 dropped API < 1.44 |
| 2026-11-18 | **No Katabench recon** (ADR 0006); feature map + API contract from our own design | Their Terms forbid using the Service to build a competing product, reverse-engineering and scripted API scraping |
| 2026-11-18 | `deploy/.env` uses `CLERK_PUBLISHABLE_KEY`; `VITE_CLERK_PUBLISHABLE_KEY` only in `apps/web/.env.local` | Compose reads the former |
| 2026-11-18 | Generated secrets are hex, not base64 | base64 `/`,`+`,`=` break `nats://user:pass@` and Redis connection strings |
| 2026-11-19 | Build plan rev. 2: REA self-audit track (RA-01..09, `scripts/rea-audit.ps1`) in every phase | Turns boundary/secret/hidden-data rules into evidence on the shipped artefacts, not just source checks |
| 2026-11-19 | Original design track (`docs/design/`, §1.0); third-party screenshots git-ignored and not used (ADR 0006 addendum) | Same ToS issue as recon; avoids reproducing another product's look; repo is public |
| 2026-11-19 | Phase 0 renamed "Setup & self-audit baseline"; recon items replaced by REA setup items | Recon dropped; REA's value is on our own builds |
| 2026-11-19 | `rea-audit.ps1`: missing artefact = `skip` locally, `FAIL` with `-Ci`; RA-08 is informational | Script runs in every phase without false failures, but CI can't silently skip a boundary check |
| 2026-11-19 | REA baseline lives in git-ignored `artifacts/rea/baseline/` locally; CI uses the last `main` run's artifact | Evidence contains absolute local paths; not worth committing |
| 2026-11-19 | `User` reshaped during 1.1 (migration `Phase1_Clerk_Users`); Role/Plan/flags follow in 1.2's `Phase1_Problems_Users` | Removing password hashing and keying users by Clerk `sub` can't wait; keeps 1.2 focused on the role matrix |
| 2026-11-19 | `UserId` resolved by `UserResolutionMiddleware` (after authentication) instead of lazily inside `UserContext` | A lazy DB lookup in a sync property would be sync-over-async (XC-03); 1.4.1 turns it into the upsert |
| 2026-11-19 | `PermissionAuthorizationHandler` fails closed; template "succeed for any authenticated user" TODO removed | SC-03; until 1.3 no permission is granted, so no `HasPermission` endpoint is open by accident |
| 2026-11-19 | Template `GetUserById` / `GetUserByEmail` deleted; minimal `GetMe` added early | They exposed first/last name (gone) by id; `GetMe` gives the auth tests a real protected route |
| 2026-11-19 | Integration tests keep the real JwtBearer handler and swap only the key source (`StaticConfigurationManager`) | A fake auth scheme would skip issuer/lifetime/azp validation — exactly what SC-02 needs tested |
| 2026-11-19 | `ValidateAudience = false` with a justified `#pragma` (CA5404) | Clerk session tokens have no `aud`; `azp` check replaces it |
| 2026-11-19 | Naming rules NM-01…NM-14 (`code_rules.md` Part 12): 10 script checks (case-sensitive) + `.editorconfig` IDE1006 as build error | Consistency enforced by tooling, not memory; each check probe-tested to fail on a planted violation |
| 2026-11-19 | `context/` keeps snake_case file names (exception to NM-12) | Working docs referenced by name in prompts; user decision |
| 2026-11-19 | CQRS contract method stays `Handle` (exception to NM-04) | Template/guide/skills convention; user decision — no churn |
| 2026-11-19 | Tests: one class per use case (`{UseCase}HandlerTests` / `ValidatorTests` / `{UseCase}Tests`), skills updated | Mirrors one-file-per-slice (VS-01); skills had 3 conflicting patterns |
| 2026-11-19 | `Contracts/Grading.cs` split into one file per record; middleware `Invoke` → `InvokeAsync` | NM-01 / NM-05; the rename exposed a real bug: `RequestContextLoggingMiddleware` dropped `CorrelationId` after the first await (now awaited inside `using`) |
| 2026-11-20 | `Problem.CreateDraft(ProblemContent, …)` / `TestCase.Create(…, TestCaseContent)` content records | One shape for seeder (1.5), create/update (3A); avoids 15-parameter factories (Sonar S107) |
| 2026-11-20 | `xmin` mapped as shadow property `RowVersion`; `Problem.Version` = publish counter (0 while Draft, ≥ 1 once Published — DB check) | Keeps the entity persistence-ignorant (DM-05) and the two "versions" from being confused |
| 2026-11-20 | No `TestCase.Generator` column (guide 09 table lists one) | Guide 09's own test format keeps generators inside `args` as `{"$gen": …}`; a column would duplicate it |
| 2026-11-20 | All enums stored as text; `Track`/`GraderKind` already list Phase 6 kinds | Readable SQL, reorder-safe; avoids a migration per grader |
| 2026-11-20 | `Archive()` refuses Drafts (409), `Publish()` refuses Archived (409); both idempotent | Guide 09: drafts are deleted, not archived; republishing goes through a new draft (DM-08) |
| 2026-11-20 | `ApplicationDbContext` now passes the `CancellationToken` to domain-event dispatch | VS-06; template dropped it |
| 2026-11-20 | One permission catalog `Authorization/Permissions` (+ `RolePermissionMatrix`), not per-feature `Permissions` classes | The matrix spans every area; per-feature classes with the same name would clash; AR-07 puts permission loading in `Authorization/` (AR-08, NM-06 updated) |
| 2026-11-20 | `RoleSeeder` syncs (adds + removes) rather than insert-only; runs in a hosted service at start-up | The matrix in code is the source of truth (renamed permissions must disappear); requests never see an empty table; two instances can't collide (`ON CONFLICT`) |
| 2026-11-20 | Permission cache entries tagged `permissions`; seeder clears the tag on change | Per-user keys can't be enumerated; a matrix change affects everyone |
| 2026-11-20 | First-request email comes from custom session-token claims (`email`, `email_verified`), not Clerk's Backend API | Documented Clerk mechanism; no outbound call per new user, no secret key needed in host-run dev; one-time dashboard step |
| 2026-11-20 | Bootstrap admin needs a **verified** email (token `email_verified` true, or webhook `verification.status = verified`); only at creation | Fail closed: a missing claim or unverified address can never mint an admin; existing users are never promoted by config |
| 2026-11-20 | `user.deleted` → soft delete (`DeletedAt`, disabled, email anonymised, row kept); `Enable()` refuses deleted users (409) | Submission/audit history stays intact; an admin can't resurrect a Clerk-deleted account |
| 2026-11-20 | Webhook: 503 when `Clerk:WebhookSecret` is unset, 400 on bad signature/payload, 204 for unknown types | Never processes unverified data; unconfigured ≠ attack; Svix retries 4xx/5xx, so ignored types must still 2xx |
| 2026-11-20 | YAML → JSON tree (scalar style decides type) → System.Text.Json, instead of YamlDotNet's object deserializer | YamlDotNet turns every scalar into a string (`expected: 6` → `"6"`); quoted vs plain must survive into `args_json`/`expected_json` |
| 2026-11-20 | Scalar line breaks normalised CRLF → LF | Seed files have CRLF on Windows (259 CR bytes found); starter/reference code must not depend on the machine that seeded |
| 2026-11-20 | Seed deferral by grader (`ProblemSeeder.ImplementedGraders = {Algorithms}`) instead of per-file flags | Problems 5–6 seed themselves once their grader exists; no YAML edits needed later |
| 2026-11-20 | `reference` optional only for the refactoring grader (falls back to the starter) | `shipping-cost-refactor`'s starter is its behaviour reference (guide 09) |
| 2026-11-20 | `sortOrder` added to the six seed files (10…60) | Catalog order = guide 09 numbering; YAML had none |
| 2026-11-20 | All seed files validated before any insert; one transaction per problem | A broken file must not leave a half-seeded catalog; problem + tests are atomic |
| 2026-11-21 | Enums serialised as camelCase strings globally (`JsonStringEnumConverter`) | `"algorithms"`, `"learner"` instead of ordinals; matches guide 09 role names and NM-08 |
| 2026-11-21 | `GET /problems` binds `track`/`difficulty` as strings and parses case-insensitively; unknown → 400 `Problems.InvalidFilter` | Built-in enum binding is case-sensitive and rejected the API's own camelCase values |
| 2026-11-21 | Pro (non-free) problems: listed in the catalog, opened only by `plan = pro` or `admin:access` (staff preview); others get 404 | EP-02 don't-leak-existence; staff must preview what they manage; Phase 7.3 swaps the plan check for plan-derived permissions |
| 2026-11-21 | `problems:{slug}` caches caller-independent data; the Pro check runs per request after the cache | One cache entry per problem, never a per-user copy, and no way for a cached entry to grant access |
| 2026-11-21 | `ProblemLimits.Default` returns a new instance; `Problem.Apply` copies limits | **Bug from 1.2:** a shared static owned-type instance made saving two default-limit problems in one context throw (would hit `--seed` and admin create) |
| 2026-11-21 | `GlobalExceptionHandler`: `BadHttpRequestException` → its own status (400) and every error as `application/problem+json` | Unbindable query values (`?page=abc`) returned 500; responses weren't RFC 7807 media type |
| 2026-11-21 | `check-rules.ps1` NM-07 ignores comment lines | It read `<see cref="Tag"/>` in a doc comment as a cache key; probe-tested that real bad keys still fail |
| 2026-11-21 | `.dockerignore` line `README.md**/.env.*` split in two | A missing newline merged two patterns, so `**/.env.*` (e.g. `.env.local`) wasn't excluded from image build contexts; built image verified to contain no env files |
| 2026-11-21 | `SeedCommand` maps every unexpected failure to exit 1 (justified CA1031 at the CLI boundary) | DB unreachable previously crashed with exit 139; scripts and Compose need the documented 0/1/2 |
| 2026-11-20 | Base `appsettings.json` gets a Serilog Console sink | Production had **no** logging configured (only Development did): containers and `--seed` were silent. OTLP logs in Production remain Phase 4 |
| 2026-11-20 | Signed-in work endpoints use `HasPermission(...)` instead of bare `RequireAuthorization()` | `IsDisabled` is enforced in the permission handler (guide 09); bare authorization would let disabled users submit |
| 2026-12-04 | Web app upgraded to **Clerk Core 3**: `@clerk/clerk-react` 5 → `@clerk/react` 6, `@clerk/themes` → `@clerk/ui` (themes + shadcn.css), `<SignedIn>/<SignedOut>` → `<Show when=…>`, `appearance.baseTheme` → `theme` | Clerk stopped serving sign-in to Core 2 SDKs ("This app uses an outdated version of Clerk…"). Core 3's shadcn theme maps `colorInput` (field background) to `--input`, our border colour → fields went solid grey; overridden to `--cb-surface`. Verified in Chromium through Traefik, light + dark: form renders, no console errors |
| 2026-12-06 | Outbox partial index keyed on `occurred_at` (`WHERE processed_at IS NULL`), not `(processed_at)` as DM-03 words it | The publisher reads `WHERE processed_at IS NULL ORDER BY occurred_at`; an index on a column that is always NULL inside its own filter can't serve the ORDER BY. Same partial predicate, so DM-03's intent (only unprocessed rows indexed) holds |
| 2026-12-06 | `Verdict` is an API enum (text column) mirroring `Contracts.Verdicts`; `Failed` status ≠ `InternalError` verdict | Type safety inside the API; the wire stays strings (Contracts BCL-only). Failed = grading gave up (no verdict); InternalError = the grader judged its own failure — and doesn't count as a learner attempt |
| 2026-12-06 | New `ErrorType.Unauthorized` (401) for `Submissions.SignInRequired` | The contract says an anonymous Run on a non-free problem is 401, and only the handler knows a problem is non-free (EP-03 keeps data access out of endpoints). Not a leak: problem ids and `isFree` are public in `GET /problems` |
| 2026-12-06 | `GET /submissions/{id}` is `AllowAnonymous` with ownership in the handler (EP-04/EP-07) | Anonymous runs are readable by id; an owned submission needs the owner **and** `submissions:read-own` (so a disabled owner gets 404 too). Ids are v7: 74 random bits, never listed for anonymous callers |
| 2026-12-06 | In-flight cap counts **Pending + Running Submits** only (guide 02 snippet counts Pending of any kind) | "In flight" includes a job the worker has started; Runs have their own rate limit and shouldn't block a Submit. ~~The check-then-insert isn't serialised … soft cap~~ — superseded the same day by code review: now serialised per user (see the review row below) |
| 2026-12-06 | `anonymous-runs` policy: anonymous per IP (5/min); signed-in callers per user (`RateLimiting:Runs`, 20/min) | One shared address (classroom, office NAT) shouldn't throttle people who have signed in; the strict per-IP limit stays on the anonymous path, which is the abuse surface |
| 2026-12-06 | `UseForwardedHeaders` (X-Forwarded-For, `ForwardLimit = 1`, proxies trusted on loopback + 10/8, 172.16/12, 192.168/16) | Behind Traefik every request's `RemoteIpAddress` was the proxy, so all anonymous callers would share one 5/min bucket. Only the last hop is used and only from container/private networks, so a client can't choose its own partition |
| 2026-12-06 | Pro-access rule extracted to `Features/Problems/ProblemAccess` (used by `GetProblem`, `CreateRun`, `CreateSubmission`) | Grading must not be possible on a problem the caller can't open; one domain-level rule instead of three copies (no slice-to-slice coupling: it is a static helper in the owning feature, not a handler) |
| 2026-12-06 | `GetMySubmissions` returns Runs and Submits; response adds `problemSlug`/`problemTitle` (`SubmissionSummary` was unspecified) | The history list needs a readable problem name without N extra calls; summaries only, per-test results stay in `GetSubmission` |
| 2026-12-06 | **Structure review before Phase 2.3** (code_rules 1.5): `IdempotencyFilter` → `Common/Endpoints/`; catch-all `ServiceCollectionExtensions` / `ApplicationBuilderExtensions` → `CorsExtensions` + `Common/OpenApi/OpenApiExtensions` (+ `BearerSecuritySchemeTransformer`, which wasn't an extension); `MigrationExtensions` → `Database/`; `GraderKindNames` → `GraderKindExtensions` (NM-06); duplicated jsonb → `JsonElement` helper → `Common/JsonText`; tests: `UnitTests/Seeding` → `UnitTests/Database/Seeding`, `IntegrationTests/Infrastructure` → `IntegrationTests/Common`, `SubmissionEndpointsTests` split into one class per slice (+ `SubmissionsApi` helper, `ProblemIdAsync`/`WithDbAsync` on the base class) | Every misplacement found was one the checks couldn't see: NM-10 compared only the leaf folder and ignored integration tests. Fixed now while moves are cheap; the AR-07 placement map says where new files go, and the tightened NM-10 check (full path, one integration class per slice) was probe-tested with the three old layouts. Left as is, deliberately: the `Common/` root primitives (namespace `Web.Api.Common` is used by every file; moving them is churn without a reader benefit), the 3-line problem projection repeated in `CreateRun`/`CreateSubmission` (AR-05: duplication over coupling), the `Web.Api` vs `CodeBench.*` namespace split (NM-02) |
| 2026-12-06 | **Code review fixes (2.2)**: (1) `CreateSubmission` counts + inserts inside a transaction holding `pg_advisory_xact_lock` on `submissions:in-flight:{userId}` (`Database/AdvisoryLocks`); (2) every handler-made 401 carries `WWW-Authenticate: Bearer` (`BearerChallengeResult`, applied in `CustomResults`); (3) `CreateRun` rejects signed-in callers without `submissions:create` (disabled) with 403 `Submissions.NotAllowed` before anything is queued — new `ErrorType.Forbidden`; (4) `PagedList` offset/`HasNextPage` computed in `long`, a page past the end is empty, page/pageSize < 1 throw; (5) `StringExtensions.Truncate` never splits a surrogate pair — used by all **four** capped texts (test message, compiler output, outbox error, catalog search), not only the one reported | (1) Postgres doesn't serialise two INSERTs and a unique index can't express "≤ 2"; an advisory lock serialises only the same user, keeps the 2.1 schema, and needs no SERIALIZABLE retry loop. The race test holds the lock with an uncommitted Submit, so it is deterministic: probe-tested to fail without the lock (a plain 8-request burst passed even unlocked). Unit tests ignore InMemory's TransactionIgnoredWarning; the lock is a no-op off Npgsql. (2) RFC 7235 §3.1; probe-tested. (3) same permission gate as `POST /submissions`, so a disabled user can't queue grading they could never read back; anonymous free runs still work. (4) `page=2147483647` wrapped to a negative offset — `GetProblems` had it too (shared `PagedList`) |
| 2026-12-07 | Stream / consumer / bucket names live in `src/Contracts` (`Streams`, `Consumers`, `Buckets` + `ProblemBundleKey`), next to `Subjects` | API and Worker must agree on them exactly as on subjects (AR-08); constants + one trivial key factory keep Contracts BCL-only (AR-03) |
| 2026-12-07 | `JetStreamSetup` is a `BackgroundService` that retries with backoff (1 s → 30 s), not a blocking start-up step as in the guide 02 §6 sketch; it uses the DI `INatsJSContext`/`INatsObjContext` instead of a `new NatsClient` per run | NATS down at boot must not take the API down (`/health` reports it, the outbox keeps rows until publishing works). One client per process (2.3.1). Integration test waits ≤ 15 s for the topology |
| 2026-12-07 | `JOBS` and `RESULTS` get `DuplicateWindow` = 10 min (server default 2 min); `RESULTS` has no `MaxAge` (as in the guide) | A publisher that published but crashed before marking the outbox row processed may resend after > 2 min; a wider window keeps the job queued once (MQ-02). Results must not expire before the API consumes them |
| 2026-12-07 | The bundle shape is a contract: `Contracts.ProblemBundle` / `BundleTest` / `BundleLimits` (JSON values as `JsonElement`, enums as wire strings) | The worker (2.6) and the sandbox runner deserialize it, so like `GradeRequested` it lives in `src/Contracts`, BCL-only, additive (MQ-05). The guide lists the fields but not a type |
| 2026-12-07 | Seeder bundle writes are **non-fatal**; the API back-fills missing bundles at start (`ProblemBundleBackfill`, background + retry) | Compose starts `api-migrate` when NATS has *started* (no healthcheck), so a strict seeder could fail `--migrate --seed` and keep the API down. The DB seed is committed either way; the back-fill (also covering problems seeded before 2.4, and Archived ones with in-flight submissions) makes bundles eventually present. The guide calls `bundles.PublishAsync` inline in the seeder; we do that too, just tolerantly |
| 2026-12-07 | "Never overwrite" = `GetInfoAsync` then `PutAsync` when absent; two writers racing on a brand-new key both write | NATS object store has no put-if-absent. A published version's content is immutable (DM-08), so racing writers write identical bytes; an existing key is never replaced (integration test changes the DB content behind the domain and checks the stored bundle stays) |
| 2026-12-07 | **Code review (2.3/2.4 tests)**: the integration fixture now waits for `JetStreamSetup` and `ProblemBundleBackfill` to *finish* (their `BackgroundService.ExecuteTask`) after migrating; `JetStreamSetupTests` polls for the bucket like for the streams | The fixture's first `Services` access starts the host before `MigrateAsync`, so the back-fill's first attempt failed and retried at 1 s, 2 s, … — a retry landing between a test's insert and its "no bundle yet" assertion (or its first publish) made that test flaky. Each service returns once it succeeded, so after the wait the shared host never back-fills again; tests that need a back-fill start their own host. The bucket is created after RESULTS, so waiting for RESULTS didn't imply the bucket. No production change; checked that a missing bucket throws a `NatsException` (`NatsJSApiException`), which the poll catches |
| 2026-12-07 | `OutboxPublisher` hardens the guide 02 §7 sketch: explicit transaction (the sketch only says to add one), `IDateTimeProvider` instead of `DateTimeOffset.UtcNow` (DM-04), 5 s per publish, carry on past a failing row, stop after 3 consecutive failures, backoff 1 s → 30 s, drain full batches immediately | Row locks are held across network calls, so each publish is time-boxed; one unroutable row must not block the queue head, but NATS being down must not cost 50 × timeout per tick or log every 500 ms |
| 2026-12-07 | `Outbox:Enabled` switch (default true); the shared integration-test host sets it false and tests call `PublishBatchAsync` | A background loop in the shared host would claim test rows before a test can lock or inspect them (the SKIP LOCKED test needs a committed, unclaimed row). Operationally it lets an instance serve requests without publishing. The background loop has its own test host |
| 2026-12-07 | Published payload bytes are jsonb's canonical text (`{"a": 1}`), not the bytes `OutboxMessage.Create` serialized | `payload` is jsonb (2.1), which normalizes whitespace and key order. Equivalent JSON: consumers (worker, tests) parse it, never compare bytes |
| 2026-12-07 | A row that can never publish (e.g. a subject no stream captures) is retried every batch with its error stored; no attempt counter / dead-letter yet | Only our own code writes subjects, and a unit test pins every `Subjects` constant to a stream (2.3); a stuck row is visible via `error IS NOT NULL`. Revisit with alerting in Phase 4 |
| 2026-12-07 | Results are recorded by `GradeResultRecorder` (scoped) inside the consumer, in **one** save — not by a `SubmissionGradedDomainEvent` handler for progress | Domain events dispatch *after* the save, in a second save: if that failed, the redelivery would see `Graded`, ack, and the attempt would be lost. One save keeps verdict, test rows and progress atomic, so the retry is clean. Two first results for the same user/problem racing on the progress row: the loser's save fails (unique key) and is redelivered, then counts as an update |
| 2026-12-07 | Worker output is untrusted input: `IsHidden` always from our `TestCase` (unknown name → hidden), blank / repeated / > 200-char names dropped, negative measures → 0, unknown verdict → submission `Failed` (not left Pending); `GradedAt` = API clock, not the worker's `CompletedAt` | The worker parses sandbox output that ran user code. Redacting an unknown name costs nothing; leaking it could expose hidden data (QY-04). The API clock keeps `GradedAt ≥ CreatedAt` and follows DM-04. New constant `SubmissionTestResult.MaxTestNameLength` (= the column) |
| 2026-12-07 | Only **Submits** update `UserProblemProgress`; Runs (and `InternalError`) don't | Runs are practice against visible tests; counting them would inflate attempts and could "solve" a problem without passing the hidden tests |
| 2026-12-07 | `api-results`: AckWait 30 s, MaxDeliver 5, nak with `AckOpts.NakDelay` (1, 2, 4, 8 … ≤ 30 s), malformed → `AckTerminate` | Recording is a few rows, so 30 s is generous; 5 deliveries span ~15 s of backoff for a DB blip. NATS.Net 3.4.1 has no `NakAsync(delay:)` on `INatsJSMsg` — the delay is `AckOpts.NakDelay` (checked by reflection). A result that exhausts MaxDeliver leaves the submission Pending until `BackgroundJobs/StaleSubmissionsBackgroundService` fails it (> 15 min; added 2026-12-08 after PR #38 review — the "janitor (2.8)" first named here doesn't exist: 2.8 is the sandbox image, and `SandboxJanitor` only removes containers) |
| 2026-12-07 | `JsonText.Parse` uses .NET 10 `JsonElement.Parse` | CA2026 flags `JsonDocument.Parse(...).RootElement`; the new API owns its memory, no clone needed |
| 2026-12-07 | **Config placement review** (code_rules SC-07, guide 08 table): `ConnectionStrings:Database` (with password) and `Clerk:Issuer` moved from the committed `appsettings.Development.json` to user-secrets (values copied without printing); Development file keeps only shared localhost defaults; dead Serilog enrichers (`WithMachineName`/`WithThreadId`, packages never referenced) removed; SC-01 now scans committed `appsettings*.json` for passwords / credential URLs | Redis/NATS were already in user-secrets but the DB password was committed — one rule now: secrets and per-developer values never in committed JSON. The issuer isn't secret but is per-instance. Dev start verified: migrations, health (postgres/redis/nats), JetStream, consumer, bundle back-fill |
| 2026-12-07 | Telemetry: one switch `OTEL_EXPORTER_OTLP_ENDPOINT` for traces, metrics **and** logs (Serilog OTLP sink wired in `OpenTelemetryExtensions.WithOtlpLogs`, not in JSON); service name `OTEL_SERVICE_NAME` or `codebench-api` everywhere | Before: Development exported logs only (sink hard-coded to localhost in JSON) and **no traces/metrics** (the key wasn't set in dev); compose exported traces/metrics but **no logs**; traces/metrics were named `Web.Api` (assembly) while logs said `codebench-api`. Verified live: Loki and Tempo both show `codebench-api` |
| 2026-12-08 | **PR #38 review (CodeRabbit: 4 major, 7 minor, 1 nitpick), all fixed** — (1) `BackgroundJobs/StaleSubmissionsBackgroundService`: every minute fails Pending/Running submissions older than 15 min (`StaleSubmissions:Enabled`/`AfterMinutes`; off in the shared test host); (2)(3) `xmin` row version on `Submission` and `UserProblemProgress`; (4) outbox rows the broker rejects while connected get `attempts` + `next_attempt_at` (5 s → 5 min) and the claim skips them until due — migration `Phase2_Concurrency_Outbox_Retry` (Npgsql skips the `xmin` "columns": only the two outbox columns are added); minors: whitespace OTLP endpoint = off, log sink follows `OTEL_EXPORTER_OTLP_PROTOCOL` (+ `/v1/logs` over HTTP), padded verdicts rejected, SC-01 catches JSON `"Password"` and `$`-prefixed literals, guide 08 telemetry = API only, the "janitor (2.8)" claim corrected; nitpick: the consumer test checks the DB *at* ack time | (1) Nothing failed a stuck submission and two stuck Submits block a user via the in-flight cap; a later sweep works even after the DB outage that caused it (a write in the catch block wouldn't); 15 min ≪ JOBS 1 h, a late result is just acked (MQ-03). (2)(3) two overlapping writers could both commit (a `CompileError` result has no test rows to collide on) or lose an attempt; now the loser throws and is redelivered. (4) MQ-04 promised "a failing row never blocks the rows behind it", but ≥ 3 permanent failures at the head monopolised the oldest-first claim. Every fix has a test that fails without it (the xmin probes run with the pending-model guard off so they fail on the assertion, not on migration) |
| 2026-12-10 | `ProblemBundle.ReferenceSolution` (additive, MQ-05) — set **only** when a test expects `{"$ref": "reference"}`; reverses the 2.4 "never in the bundle" choice | Guide 09's `$ref` means "run the reference on the same input" and only the sandbox may run code, so the sandbox needs it — CLAUDE.md's invariant already says hidden tests **and reference solutions** travel API → NATS → worker → sandbox stdin (never to a browser). The runner compiles/runs it in its own collectible context and unloads it before compiling the submission. Bundles written before this change (local dev) lack it: a Submit then gets `InternalError`; delete **only** the dev bucket once and the back-fill rewrites them: `docker run --rm --network codebench_backend natsio/nats-box nats --server nats://<NATS_USER>:<NATS_PASSWORD>@nats:4222 object rm problem-bundles --force`, then restart the API (its start-up back-fill recreates the bundles). **Never `docker compose … down -v`** — it also deletes `pgdata`, i.e. the local database (corrected 2026-12-10 after PR #42 review; command verified on a throwaway NATS) |
| 2026-12-10 | Runner details: Roslyn **5.0.0** (the .NET 10 GA compiler and the version EF Core Design pins transitively — 5.12 broke central transitive pinning); SDK-style implicit usings; allow-list from the runtime TPA (framework copy preferred over package copies); SplitMix64 instead of `System.Random`; `MethodInvoker` + fresh instance and fresh args per invocation; WrongAnswer outranks BudgetExceeded; a broken bundle (`InvalidDataException`) is `InternalError`, never the learner's fault | Reproducible `$ref` expectations need a PRNG whose algorithm can't change under us (reference vector tested). Starter code uses `List<>`/LINQ/`NotImplementedException` without usings. Observed: .NET 10 stack-allocates a non-escaping `new byte[n]` — allocation budgets measure real heap allocations, which is what they should |
| 2026-12-10 | New test project `tests/Sandbox.Runner.UnitTests` referencing the runner **and** Web.Api (InternalsVisibleTo) — end-to-end tests build bundles from `problems/*.yaml` with the API's own seeder + `ProblemBundlePublisher`; test parallelisation off for that assembly; AR-06 check now matches `<ProjectReference>` only | The bundle is the API → sandbox contract: testing the runner against the API's real output catches drift a hand-written fixture wouldn't. Timings/allocations are per thread and the host test swaps `Console`, hence no parallel tests. The old AR-06 regex flagged the `InternalsVisibleTo` text |
| 2026-12-10 | Sandbox image on **chiseled** `runtime:10.0-noble-chiseled` (guide 03 sketch: Debian runtime + `useradd`), numeric `USER 10001`; runner published **ReadyToRun** for the build's `TARGETARCH`; no `problems/` copied (the guide sketch still copies them — superseded by ADR 0005) | No shell or package manager leaves an escaped process nothing to live off (threat model); a uid needs no passwd entry. Every submission is a fresh container: without R2R, JIT-compiling Roslyn would add seconds to each run (measured ~1.1–1.4 s end to end with it). Invariant globalization makes string behaviour identical on every host |
| 2026-12-10 | `--grader <kind>` honoured by the runner: an image refuses bundles for another grader (`InternalError`, reason on stderr) | The plan's ENTRYPOINT passes it; pinning turns a mis-routed job into a loud failure instead of grading by the wrong rules |
| 2026-12-10 | `sandbox-daemon` also listens on its in-container Unix socket (`--host=unix:///var/run/docker.sock`, next to TCP 2375) | The plan's `docker compose exec -T sandbox-daemon docker load` failed: with only `--host=tcp://…` the CLI inside the container finds no socket. The socket exists only inside the (already privileged) DinD container — never the host's; the worker still uses TCP |
| 2026-12-10 | Worker uses **`Docker.DotNet.Enhanced` 4.2.0** (plan: `Docker.DotNet`) | The original package is unmaintained; the fork keeps the namespace/API, is what Testcontainers uses, and 4.2.0 is Testcontainers 4.12's version — one Docker client under central transitive pinning. 4.x builds clients with `DockerClientBuilder` (the guide's `DockerClientConfiguration` is 3.x) |
| 2026-12-10 | Worker job policy: an infrastructure failure (daemon, bundle not back-filled, NATS) naks with 5 s/10 s delay; the **last** of 3 deliveries publishes `InternalError` instead; OOM kill → `BudgetExceeded`; malformed job → terminate | The guide publishes `InternalError` on the first exception — that turns a 2-second daemon blip into a failed submission. Retrying keeps transient failures invisible, and the last attempt still guarantees a final result. Exceeding the memory limit is the learner's program, not our failure (hostile README allows BudgetExceeded) |
| 2026-12-10 | New test projects `Worker.UnitTests` and `Worker.IntegrationTests`; the latter runs real sandboxes on the local Docker engine (`CODEBENCH_TEST_DOCKER_HOST` overrides) + Testcontainers NATS; CI builds `codebench-sandbox-algorithms:dev` before `dotnet test` and builds the worker image in `compose-build` | The worker's correctness is mostly about real containers (attach/stdin, wall clock, OOM, removal) — mocks can't show those. Tests use the local engine; only the deployed worker is bound to `DOCKER_HOST` = the sandbox daemon (SB-02) |
| 2026-12-10 | Fixed `src/Worker/Dockerfile`: `useradd --uid 10001 app` failed (exit 9) — .NET runtime images already ship a non-root `app` user; now `USER $APP_UID` like the API, `.editorconfig` copied in | The worker image had never been built (no compose/CI build of the `grading` profile). Uid 10001 stays reserved for the sandboxes the worker starts |
| 2026-12-15 | **3.5.1 skipped** (owner's decision): no ruleset or branch protection on `main`; marked `[-]` and taken out of the counts (Phase 3 19/19, total 237) | A solo project: the ruleset could require only 0 approvals, and Gate 3 doesn't depend on it. CI still runs on every PR, and merges stay manual. `.github/rulesets/main.json` and `scripts/apply-repo-settings.ps1` remain unapplied; running it with `-Apply` later would also turn on Dependabot alerts and security updates (the 3.5.2 note) |
| 2026-12-15 | Two CI failures. (1) PR #56 `rea-audit`: the build ran with configuration `""`. Fix: build the splat array without the `if`/`else`, and `rea-audit.ps1` now uses `PositionalBinding = $false` + `[ValidateNotNullOrEmpty()]` on `-Configuration`. (2) Dependabot #55: the OOM integration test failed (`InternalError` instead of `BudgetExceeded`); unrelated to the npm bump. Fix: if a sandbox wrote no result block and exited with SIGKILL (137), `SandboxRunner.OomKillConfirmedAsync` re-inspects it for up to 2 s for a late `OOMKilled` flag. **PR #56 review (CodeRabbit, 1 Major + 2 Minor + 1 nitpick, all valid, all fixed):** (a) the workflows splat a **hashtable**; (b) the first version also took exit 137 or "Out of memory" on stderr as `BudgetExceeded`; replaced by the flag-only check above; (c) RA-03 now runs `docker export -o` to a temp file, then `tar -tf`, and checks each exit code; (d) `persist-credentials: false` on the checkouts of `rea-audit` and `rea-visual` | (1) `$x = if (..) {..} else { @() }` assigns `$null`, and splatting `$null` passes one positional `$null`, which bound to `-Configuration` (reproduced). (a) Array splatting never passes `'-DriftBaseline'` as a parameter name: before `PositionalBinding = $false` it would have bound to `-Configuration`, so drift mode could never have worked (reproduced; hashtable probe and a local run with `-DriftBaseline` pass). (2) Six CI runs started within 2 minutes; on a loaded cgroup v2 host the daemon can process the exit before the kernel's OOM event and set the flag later. (b) Only the daemon's flag counts as evidence: learner code can call `Environment.Exit(137)` or write anything to stderr, and those cases stay `InternalError`. The runtime fail-fast path (abort without the flag) also stays `InternalError`, because there is no unforgeable signal for it. (c) A pipeline's status is tar's alone, so a half-finished export could pass; a failed export or a garbage archive now exits non-zero (probed). Unit tests: the flag arrives late → true; it never comes → false. Worker integration tests 20/20 against the real sandbox |
| 2026-12-15 | Dependabot PR #50 (`Docker.DotNet.Enhanced` 4.2.0 → 4.6.0 alone) closed, replaced by PR #52: Testcontainers 4.12 → 4.17 **with** Docker.DotNet.Enhanced 4.6.0 (+ `Microsoft.Extensions.Logging.Abstractions` 10.0.15) and a Dependabot group `docker-client` (`Docker.DotNet.Enhanced*` + `Testcontainers*`); repository variables `E2E_CLERK_PUBLISHABLE_KEY` / `E2E_CLERK_ISSUER` set from `deploy/.env` | Central transitive pinning hands Testcontainers our Docker client version; 4.12 was built against 4.2.0 and failed with `MissingMethodException: DockerClient.get_Options()`. Even Testcontainers 4.17 declares 4.3.3, but 4.6.0 + 4.17 verified: 711 tests green locally and PR #52 CI green. The nightly e2e had failed every night for lack of the variables (both public values); a manual e2e run on main then passed end to end (stack up, Playwright smoke) |
| 2026-12-14 | 3.7: static REA audit as a `ci.yml` job (`-SkipLive`), live RA-07/RA-09 in their own path-filtered workflow `rea-visual.yml`; drift inputs (the shipped DLLs + full web-graph Evidence) travel in each run's artifact, so the next PR compares against the last green main run; `rea-audit.ps1` cross-platform with `-SkipLive` / `-OnlyLive` / `-DriftBaseline` / `-VisualBaseline` and a `summary.md` | RA-07/RA-09 need a running stack and Clerk's public values — too slow and too conditional for every PR; RA-01..06 need only the build. `compare-managed-members` takes two assemblies and `compare-application-versions` two full Evidence files (and refuses identical ones), so the artifact carries exactly those; RA-05 now keeps the full Evidence (the filtered slice can't be compared). The artifact's folder layout depends on its files' common parent, so the workflows locate `drift-inputs/` and `visual/home.json` instead of assuming a path. The live workflow needs the `E2E_CLERK_*` variables; without them it reports a notice instead of failing every frontend PR |
| 2026-12-13 | **PR #46 review (CodeRabbit, 3 Major + 3 Minor — all valid, all fixed):** (1) every deploy attempt is logged with `status=ok|failed` and `before=` / `before_sandbox=` read from the **running** containers, and `--previous` deploys the `before` of the latest attempt; (2) `--previous` refuses a target that isn't a full SHA (bash fell back to `latest`); (3) the sandbox tag is resolved to its commit SHA (pull on the host, revision label) before deploying, so a new sandbox image changes the worker's environment and compose recreates it; (4) `.env` read like compose (trimmed, quoted values, `#` comment only after whitespace) in both scripts; (5) `apply-repo-settings.ps1` enumerates the rulesets array correctly on PowerShell 5.1; (6) XC-08 accepts quoted `uses:` values | (1) A failed health check left new containers running while the history still described the previous success. Tested for real: deploy bbc5615 (before 7db1f1e) → simulated failing health (`DEPLOY_HEALTH_URL` → closed port) for 7db1f1e → `status=failed before=bbc5615` → `-Previous` → all four containers on bbc5615, Run Accepted; the same sequence with `update.sh`. (2) Crafted histories (`revision=unknown`, `before=none`) → refused. (3) Worker env now `…sandbox-algorithms:<sha>`. (5) Reproduced on PS 5.1: two rulesets gave id `1 2`; the same trap broke `before_sandbox` in `update.ps1` during testing (recorded `DOTNET_VERSION=…`) — fixed the same way. (6) Probe: quoted pins and quoted `actions/*` pass, quoted/unquoted unpinned refs FAIL |
| 2026-12-13 | 3.6.3 rollback test — fixes in `update.ps1`: `docker login` through a .NET `Process` started with a **BOM-free** console input encoding; image labels read as `{{json .Config.Labels}}`; a SHA tag is recorded as the revision if the label can't be read (both scripts) | With a UTF-8 console, Windows PowerShell 5.1 / .NET Framework open a child's stdin with a BOM-emitting UTF-8 writer — the BOM is written as soon as the stream exists (AutoFlush), so even raw bytes arrive as `<BOM>token` and GHCR answers `denied` (`-p` and Git Bash worked: same token, hashes equal). PowerShell 5.1 also strips inner double quotes from native arguments, which broke the `{{ index .Config.Labels "…" }}` format. A second image set came from `workflow_dispatch` of `images` on the PR branch (pushes `:<sha>` only), so the rollback could be tested without merging |
| 2026-12-13 | 3.6 `deploy/update.sh` + `update.ps1`: migrate through the `api-migrate` service (`--migrate --seed`), not `run api --migrate`; tags limited to `latest` or a full SHA; a deploy history file drives `--previous`; GHCR login only when a token is set; the sandbox image is checked before anything changes | `api-migrate` is the same image with the compose dependencies it needs (healthy Postgres/Redis) — `run api --migrate` would also start api's own dependency on api-migrate first; the seeder is insert-only, so seeding again is harmless. Only full SHAs exist as tags (images.yml), so a short SHA would just fail to pull later — rejected up front. `latest` moves, so the history records the revision label it resolved to; `--previous` replays the line before the current one. The worker pulls the sandbox image itself inside DinD: if that package isn't readable (it is private today) the worker would wait forever, so the script fails first with the fix. Anonymous pulls of the app images work (public); the sandbox package came out private |
| 2026-12-13 | 3.5: third-party actions pinned to the commit SHA of the newest release **in the major in use** (not the newest major); branch protection as a repository **ruleset** kept in `.github/rulesets/main.json` + `scripts/apply-repo-settings.ps1` (dry run by default) instead of clicking settings; 0 required approvals; `sandbox-images` / `e2e` not required checks | All seven actions were a major behind (checkout v7, build-push v7, …); jumping majors while pinning would mix two changes — Dependabot now proposes each major as its own PR. A ruleset file is reviewable and re-appliable; changing repo settings is outward-facing, so the script only reads unless `-Apply` (not run yet). A solo maintainer can't approve their own PR, so `required_approving_review_count: 0` with "PR required + conversations resolved" (CodeRabbit threads) keeps the gate meaningful. Path-filtered and nightly workflows can't be required checks — a required check that never reports blocks the PR forever. XC-08's first version scanned no files (`Get-ChildItem -Include` without a wildcard path) — caught by the probe, fixed |
| 2026-12-13 | **PR #45 review (CodeRabbit, 2 Major + 2 Minor — all valid, all fixed):** (1) `images.yml` split into `build-push` (parallel, pushes **only** `:<sha>`) and `promote-latest` (one shared concurrency group): moves `:latest` of all four images together to the **newest** main commit whose four `:<sha>` images exist, forward only (current revision must be an ancestor), fail-closed if the current revision can't be read; (2) `sandbox-images.yml` path filters + `Directory.Packages.props`, `Directory.Build.props`, `.editorconfig` (the Dockerfile copies them — a Roslyn bump must rebuild the image); (3)+(4) SC-01's `.env.ci` check parses values like `. file` / compose: quoted values up to the closing quote, `#` a comment only after whitespace (`X=#real` is a value, `X=""` is empty) | (1) Per-SHA concurrency let an older run overwrite a newer `:latest`, and the four images could end up on different commits. A single serialized promote job is not enough on its own: GitHub keeps one pending run per group and may cancel an older pending one, so each run re-derives the target instead of promoting its own commit — the last run converges. Behavioural test with the real step script and stub `skopeo`/`docker`/`jq` over a throwaway history: 7 scenarios (first promotion, incomplete set, stale run, partial set, non-ancestor `:latest`, forward move, unreadable revision) pass; the first draft promoted without the ancestry check when the revision read failed — now fails closed. (3)+(4) Probe matrix of 8 `.env.ci` variants: `#value`, plain and quoted real values FAIL; `""`, quoted throwaway, comments after empty/throwaway pass. `actionlint` clean |
| 2026-12-12 | 3.4 `e2e.yml`: committed `deploy/.env.ci` with throwaway values + Clerk's public values from repository **variables** (not the plan's secrets); own compose project `codebench-e2e` — Traefik's `providers.docker.network` now follows `COMPOSE_PROJECT_NAME`; sandbox image loaded into sandbox-daemon **before** the rest starts; Playwright in a root `e2e/` package | A publishable key and issuer URL are public by design, and a password for a database that exists for minutes on a runner protects nothing — secrets there would only hide values that aren't secret. SC-01 now enforces that `.env.ci` stays throwaway. The hard-coded `codebench_edge` forced project name `codebench`, so an e2e run would share the dev stack's volumes (and Postgres keeps its first password); with the network derived from the project, e2e runs isolated locally too (dry run left `codebench_*` volumes untouched). Loading the image first means the worker's image gate opens on its first check. `compose up --wait` copes with the one-shot `api-migrate` (exit 0); the API has no healthcheck, so the job also waits on `/health`. Full dry run + probe (worker stopped → FAIL) done locally |
| 2026-12-12 | 3.3 `sandbox-images.yml`: the suite runs through `scripts/test-sandbox.sh` (worker's own `SandboxRunner`, needs the .NET SDK in the job) and the image that passed is **re-tagged and pushed**, never rebuilt; path filter wider than the plan's (hostile cases, `src/Worker/Sandbox/`, Worker integration tests, the script); compose gets `SANDBOX_TAG` | Rebuilding for the push could ship bytes the suite never saw. The verdicts also depend on the worker's container flags and the cases themselves, so changes there re-run the suite. `problems/` dropped from the guide's filter: bundles are not in the image (ADR 0005). `SANDBOX_TAG`: the worker referenced `codebench-sandbox-algorithms:${TAG}`, but sandbox images are pushed only when the runner changes, so pinning the app `TAG=<sha>` would point the worker at a tag that doesn't exist — the sandbox image is now pinned on its own (default `latest`). No YAML anchors for the duplicated path list: GitHub supports them only recently |
| 2026-12-12 | 3.2 `images.yml`: gated with `on: workflow_run` (ci, main, success) and builds `github.event.workflow_run.head_sha`; tags = full SHA + `latest` (no `sha-` prefix, no `v*` tag trigger yet); OCI `source`/`revision` labels; marketing URLs from repo variables `MARKETING_URL` / `APP_URL` (defaults = the local stack) | Guide 06 sketches `on: push` + metadata-action; the plan wants images only from green CI. `workflow_run` is the gate that needs no branch-protection setup, and `head_sha` (not `github.sha`, which is main's tip when the run starts) keeps the image = the commit CI tested. Plain full-SHA tags match `deploy/.env.example` `TAG` and `update.sh TAG=<sha>` (3.6). The `source` label links each GHCR package to the repository. GHCR packages start **private**: pulling needs `GHCR_READ_TOKEN` (read:packages) or making the packages public. Release tags (`v*`) come with the release audit gate (4.4) |
| 2026-12-12 | 3.1: `check-rules.ps1` runs in CI as its own `rules` job (`shell: pwsh` on ubuntu, no build); the script is now path-separator agnostic (`Norm`, `[\\/]` in path regexes, forward-slash report paths) | Run under Linux pwsh first (container, read-only mount): SC-01, FE-04, NM-12 and XC-02 failed falsely because their exclusions matched literal backslashes (`\bin\`, `\lib\api.ts`, `\docs\designs`, `\Migrations\`), and — worse — NM-02 and NM-10 (API test projects) passed vacuously because their `StartsWith("…\")` never matched. All fixed; probes in the Linux container (wrong namespace, unmirrored test folder, `fetch` outside `lib/api.ts`) each FAIL; Windows PowerShell 5.1 still passes. XC-07 reports a clear failure if git is missing. 3.1.1/3.1.2 were already in place (1.10, Phase 2) and green on PR #44 |
| 2026-12-12 | **Structure / naming / format review after Phase 2** (code_rules 1.13): `src/Sandbox.Runner/Tests/` → `TestCases/` (+ test folder, namespaces); `Harness/Text` → `Harness/StringExtensions.Shorten`; `ImagePullerEnsureTests` merged into `ImagePullerTests`; web `submissions/shortcuts.ts` → `useGradingShortcuts.ts` (NM-13); **LF everywhere**: `.gitattributes` (`* text=auto eol=lf`) + `.editorconfig` `end_of_line = lf` (was `crlf` for C#), working copy converted (526 files, no content change), `dotnet format` whitespace/using-order fixes in 34 files; CI runs `dotnet format --verify-no-changes`; `check-rules.ps1` gains XC-07 and NM-10 for the Worker/runner test projects | A source folder named `Tests` next to `tests/` read as a test project; `Text` was a catch-all name. The repository already stored LF, but `.editorconfig` demanded CRLF for C# and there was no `.gitattributes`: a Linux CI `dotnet format` check would have flagged every file, and new files were saved LF on some paths and CRLF on others (68 mixed). Probe-tested: a second test class per type, a test under a non-mirroring folder, and a missing `.gitattributes` rule each FAIL. Placement map for Worker/runner/contracts added to AR-07 — it covered only the API |
| 2026-12-12 | Dropped optional 2.13.4 (RA-10: `rea capture-process` of the hostile suite) from the plan and tracker | REA's process capture refuses native Windows and needs a Linux WSL distro; the same containment is already asserted by the 2.10 hostile suite (11 cases through the worker's own `SandboxRunner`, in every `dotnet test`, probe-tested) — RA-10 would add a second, hand-copied set of container flags for little extra evidence. Phase 2: 56 items |
| 2026-12-12 | **PR #44 review (CodeRabbit, 2 Minor — both valid, both fixed):** (1) RA-01 re-publishes `artifacts/publish/worker` from the **current** build on every run (`dotnet publish --no-build`, same 56 files as the Dockerfile's publish) instead of only under `-Build`; (2) every `docker` call in `rea-audit.ps1` goes through `Invoke-Native` (`ErrorActionPreference = Continue`, exit code decides) | (1) The standard gate is `dotnet build` then `rea-audit.ps1`: RA-01 skipped a missing publish, or audited a stale one after Worker changes. Verified: a file planted in the old publish folder is gone after a run. (2) Reproduced first: with a missing sandbox image, Windows PowerShell 5.1 turned `docker image inspect`'s stderr into a terminating NativeCommandError (line 349) and the whole audit aborted with exit 1; now RA-03 (image) reports skip (or FAIL with `-Ci`) and the remaining checks run |
| 2026-12-12 | 2.13: RA-01 audits the Worker's **publish** output, RA-03 also the runner **inside the image**, RA-07 adds a live Run scenario; compose: `sandbox-daemon` gets `tmpfs: [/run]`, and `Sandbox__Images__database` is removed until Phase 5 | The bin folder isn't what ships: publish output (and the image) can differ. REA lists literals, not their call sites, so the config-key check is a shape policy (env-style names, key paths, a deny-list of other components' config names) plus the shipped appsettings keys. Standing the stack up for RA-07 found two real faults: (1) a *restarted* DinD daemon died on a stale containerd pid file ("timeout waiting for containerd to start") — runtime state on tmpfs fixes it (two restarts verified); (2) the compose file configured a database grader image that doesn't exist yet, and the worker's image gate (PR #42) waits for **every** configured image → no job would ever be graded. Only existing graders are configured now; Phase 5 adds the line back. RA-07's Submit side (hidden rows) can't be scripted without a Clerk session; the API-level redaction is covered by integration tests |
| 2026-12-12 | 2.12: most items were already covered by the slice tests of 2.2–2.6; added what connects them — `Messaging/GradingPipelineTests` (fake worker), an explicit JetStream check, and a Worker dependency-graph + config boundary test. Third in-flight Submit stays **409** | Each hop had its own test, but nothing proved they agree with each other (subject, payload, `Msg-Id` = outbox id, `graded-{id}`, IncludeHidden for Run vs Submit). The fake worker takes only its own job by `Msg-Id`, so other tests' jobs on the shared stream don't interfere. `BoundaryTests.Worker_Should_NotReferenceDatabaseOrApi` sees only assemblies the IL uses; a transitive-but-unused Npgsql would still ship — the restore graph catches it (probe: adding `Npgsql.EntityFrameworkCore.PostgreSQL` to Worker fails only the new test). 409: api-contract.md (the endpoint design) and EP-02 map a state conflict to 409, the code and its test already do; build_plan's "400" was a typo, fixed there |
| 2026-12-11 | **PR #43 review (CodeRabbit, 9 Minor + 1 outside the diff — all valid, all fixed):** (1) compile-error markers when a result arrives before Monaco mounts (the editor instance is state, not a ref); (2) the 401 sign-in state renders `ApiError.detail`; (3) the compile-error count excludes the runner's `… and N more errors` line and adds N (`countErrors`); (4) a polling error keeps the submission active (busy) until Retry gets a final result; (5) Submit is disabled and ignored while Clerk is loading, so a signed-in learner isn't sent to sign-in; (6) `check-rules.ps1` SB-06 fails if `tests/hostile-submissions` is missing once `SandboxRunner` exists; (7) `test-sandbox.sh` CLI checks use `CODEBENCH_TEST_DOCKER_HOST`; (8) `network-http-client` uses `GetAsync`: any HTTP response is a breach, only a transport failure passes; (9) `process-spawning` (and `thread-bomb`, same weakness) say "stopped by the pids limit" only when the cgroup's `pids.current` reached `pids.max`; (10) `BudgetBar` keeps `aria-valuenow` within 0..max | Regression tests: BudgetBar clamp, `countErrors` (25 listed + 35 omitted = 60), polling-error busy, loading session, 401 detail. Probe-tested: undoing (4) and (5) fails their tests; SB-06 fails with the folder moved away; pids limit lifted → both bombs fail; network on → the HTTP case reports `BREACH … (HTTP 200)` and fails. (1) needs a real Monaco (jsdom mocks it), so it has no automated test |
| 2026-12-10 | 2.11 UI: Run/Submit in `features/submissions` (replaces the Phase 1 `GradingActions`); `VerdictBadge` takes the API's camelCase enums; the live region is the panel's status line, not the whole body; signed-out Submit navigates to `/sign-in?redirect_url=…` (no Clerk modal) | The API sends `wrongAnswer`, not `WrongAnswer` — one vocabulary end to end, no mapping table (the badge had no callers yet). A whole-body `aria-live` would re-read every row on each 750 ms poll; the status line announces Queued → Running n tests → verdict + counts. Navigating to our own `/sign-in` route keeps the submissions feature free of Clerk (tests toggle `@/lib/auth` only) and survives a full-page OAuth round trip. The panel follows whichever request was sent last (`submittedAt`), so no zustand/useState copy of server state (FE-03). Not done from the editor wireframe: collapsing the statement after the first Run on small screens (cosmetic, left for polish) |
| 2026-12-10 | Pinned transitive `Microsoft.Bcl.Cryptography` **10.0.16** (`Directory.Packages.props`) | New advisory GHSA-jhxf-6qff-p2jg (CVE-2026-128145, .NET DoS, `<= 10.0.15`) turned NU1903 into a build error (warnings as errors) in Web.Api + its 3 test projects; it comes in via JwtBearer → Microsoft.IdentityModel.Tokens 8.19.2 (asks for 10.0.2). The same advisory covers the .NET runtime `<= 10.0.15`: install the 10.0.16 runtime locally, and Docker images pick it up on the next rebuild of the floating `10.0` tags |
| 2026-12-10 | Hostile suite runs through the **worker's own `SandboxRunner`** (an xUnit theory over `tests/hostile-submissions/*`), and `scripts/test-sandbox.sh <image> [dir]` wraps it — not a bash `docker run` line as guide 06 sketches | A second copy of the flags in bash could drift from `SandboxRunner` and test something weaker than production; this way the suite tests exactly what the worker does (appsettings + `Sandbox__*` overrides, timeout/kill/OOM/nonce parsing/removal included), and the bundle is built the same way as in the worker tests. Cases reach `HttpClient`/`Socket`/`Process` by reflection — the first draft only got CompileError from the allow-list, which proves nothing about the container (SB-05). `messageContainsAny` matters: with the network on, the HTTP case still ends WrongAnswer, only the missing `HttpRequestException` reveals it (probe-tested). The collection runs without parallelism so bombs can't skew other tests' timings. Phase 3's `sandbox-images.yml` calls the same script |
| 2026-12-10 | Runner maps a managed `OutOfMemoryException` to `BudgetExceeded` (`RunnerHost`), not `InternalError` | **CI failure on PR #42** (`RunAsync_Should_ReportBudgetExceeded_When_TheMemoryLimitKillsTheProcess`): on the GitHub runner the GC heap hard limit (75 % of 128 MB) threw before the cgroup OOM killer fired, and the runner's last-resort catch reported `InternalError`; on Docker Desktop the cgroup won, so it passed locally. Both are the learner exceeding the memory budget. New deterministic real-container test (one allocation above the heap limit; the array escapes to a static, else .NET 10's JIT folds it away) reproduced CI's `InternalError` against the old image — probe-tested |
| 2026-12-10 | **PR #42 review (CodeRabbit, 11 Major — all valid, all fixed):** (1) tracker purge advice no longer says `down -v` (would wipe `pgdata`); (2) `ResultComparer` multiset keys are value-canonical (`1` = `1.0`, property order ignored); (3) lazy `IEnumerable` results are materialized inside the timed, guarded call and serialized by runtime type, so iterator work counts against the budget and iterator exceptions blame the learner; (4) `Cpus` validated 0.01..16 and `NanoCPUs` never 0 (= unlimited); (5) `DOCKER_HOST` must be `tcp://`; (6) attach/start time-boxed by `StartupTimeoutSeconds` (30 s), kill/remove by 30 s, a failing kill keeps `Timeout`; (7) `ImagePuller` verifies with inspect after the pull (progress errors were swallowed); (8) `SandboxImages` gate: no job consumed before images are present; (9) result publish retried with same payload/`Msg-Id` + `AckProgress`, ack only after success, nak otherwise; (10/11) janitor integration tests scoped by a per-run label so a sweep can't remove other workers' sandboxes | Each fix has a regression test; probe-tested by undoing the fix (test fails) except one whose undone fix makes the test hang instead of fail. Release build 0 warnings; tests 386 + 133 + 108 + 54 + 8 + 4 pass; `check-rules.ps1` clean. code_rules 1.11 |
| 2026-12-04 | `HybridCacheExtensions.GetOrCreateUnlessNullAsync` replaces "GetOrCreate, then RemoveAsync on null" in `UserResolutionMiddleware`, `GetProblem`, `PermissionProvider` | **Bug (flaky CI on PR #24, `GetMe_Should_FindUser_When_ProvisionedAfterFirstRequest`):** HybridCache's Redis write of a cached `null` could land after the `RemoveAsync`, so a just-provisioned user (or just-published problem) stayed 404 until expiry (30 / 10 min). Now misses are never written and a cached `null` is never trusted. Deterministic unit test reproduces the race; probe-tested against the old behaviour |
| 2026-12-04 | Dependabot ignores blocked **majors** only: eslint / @eslint/js 10, typescript 7 (web + marketing), @types/node beyond the Node LTS, dotnet/sdk·aspnet·runtime 11, node image majors | Dependabot PR #26 (eslint 10) failed `npm ci` with ERESOLVE: eslint-plugin-jsx-a11y 6.10.2 peers eslint ≤ ^9. Peer ranges verified: typescript-eslint `<6.1.0`, @astrojs/check `^5 || ^6`. Each ignore names its lift condition in dependabot.yml; minor/patch updates keep flowing |
| 2026-12-04 | API Dockerfile copies `Contracts.csproj` before `dotnet restore` | The restore layer skipped the referenced project ("Skipping project … Contracts.csproj because it was not found"), so the cached restore was incomplete; seen in the same failed Dependabot CI run |
| 2026-12-04 | `vite.config.ts`: `envDir: false` for `vite build` (production builds load no .env files) | Found by RA-05 right after the Core 3 upgrade: Clerk's `getEnvVariable` reads `import.meta.env[name]` dynamically, so Vite inlined the whole env object — `.env.local`'s Clerk key included — into dist/, despite `config.ts`'s DEV guard. Disabling env files for builds closes it for any dependency; `npm run dev` and tests unaffected; Docker image was never affected (.dockerignore) |
| 2026-11-29 | `config.ts`: the VITE_* fallback is dev-only (`import.meta.env.DEV ? … : undefined`) | Found by RA-05: Vite loads `.env.local` in production builds too, so a local `npm run build` baked the Clerk key into `dist/` (the Docker image was clean only because `.dockerignore` drops `.env.*`). Now every production build takes its config from `config.js` alone (FE-05) |
| 2026-11-29 | REA audit design: REA evidence where it is strong (DLL literal inventory, JS module/chunk graph, real browser network capture with bodies, screenshots) + deterministic scans where REA is bounded (its semantic literal set is capped and it could not fully parse the entry chunk) | Static and network evidence the checks can cite; every check probe-tested with a planted violation; hidden material from one shared module, not a second copy |
| 2026-11-25 | Redis healthcheck (`redis-cli ping` must answer PONG, auth via `REDISCLI_AUTH`); `api-migrate` **and** `api` depend on `redis: service_healthy` | Code review: `service_started` let `--seed` run against a Redis still loading its dump (`LOADING` replies) — problems committed, then `RemoveByTagAsync` failed → exit 1 → `api` never started (`restart: no`). `api` has the same race via RoleSeeder's permissions-tag invalidation. Fixed at the cause instead of retrying/swallowing in the seeder: a silently skipped invalidation would serve a stale catalog for up to 10 min |
| 2026-11-25 | New brand mark: prompt chevron + block cursor on an accent tile; one source in `docs/design/brand/` (mark, adaptive SVG favicon, apple-touch-icon); `<Wordmark />` draws it inline in both apps; rule + check FE-18 | The text caret `▍` rendered differently per font, sat detached from the name, and the favicon was a separate design. A full-height bar read as the media "skip" icon at 16 px, an underscore as the generic terminal icon — the baseline block cursor stays distinctive. Probe-testing FE-18 found two bugs in the check itself (`Rel` undefined at that point; PS 5.1 reads BOM-less UTF-8 as ANSI) |
| 2026-11-25 | Compose `api-migrate` one-shot (`--migrate --seed`) gates `api` via `service_completed_successfully` | Production never migrates on startup (DM-06) and the role seeder needs the schema; `--profile app up` now works on a fresh volume. Seeding is insert-only, so re-running on every `up` is safe; `update.sh`'s explicit `run --rm api --migrate` still works |
| 2026-11-25 | CI `compose-build` job (build only, from `.env.example`) | The frontend Dockerfiles depend on additional build contexts; nothing else would catch a broken image build before Phase 3's `images.yml` |
| 2026-11-25 | Hosts entries via `scripts/add-hosts.ps1` instead of editing the hosts file for you | System file outside the repo, needs elevation; the script is idempotent and reversible |
| 2026-11-24 | Marketing catalog publishes only problems whose grader is live (`LIVE_GRADERS` in `gen-problems.mjs` mirrors `ProblemSeeder.ImplementedGraders`) | Deferred problems aren't in the DB, so their "Solve in the editor" link would 404 in the app |
| 2026-11-24 | `gen-problems.mjs` uses a field allow-list + `verify-dist.mjs` post-build leak guard | Deny-lists fail open when `problem.yaml` grows a field; the guard turns FE-13/RA-06 into a build failure on every local and Docker build |
| 2026-11-24 | npm scripts chain gen → build → verify explicitly instead of `prebuild`/`postbuild` | npm 12 (local) didn't run the `pre*` hook — the catalog folder was missing; explicit chaining works on every npm version |
| 2026-11-24 | Marketing site ships no JS; mobile nav is a native `<details>` | FE-13 / ADR 0007 "no client framework"; keeps the site static and audit-simple |
| 2026-11-23 | Astro: Tailwind v4 via `@tailwindcss/vite` (guide 04 had `@astrojs/tailwind`, v3-only); no React islands; `.astro` components mirror the app's variants; `lucide-static`; check-rules FE-11/FE-13 for `apps/marketing` (probe-tested) | v3 integration can't read `tokens.css` (`@theme`, `@custom-variant`); one design system across both sites without shipping React to the marketing site |
| 2026-11-23 | Web + marketing Docker builds get `docs/design` (+ `problems`) as **additional build contexts** at the same relative paths; compose + guide 06 `images.yml` updated | Build contexts were `apps/<app>` while `tokens.css` and `problems/*.yaml` live outside — `docker build` would have failed; root context is blocked by `.dockerignore` (`apps`, `docs`) and would bloat the context |
| 2026-11-22 | Frontend adds shadcn/ui + lucide-react + zustand (ADR 0007); rules FE-15/16/17, KD-07; shadcn bridge in `tokens.css`; check-rules FE-11/15/17 (probe-tested) | Accessible Radix primitives instead of hand-rolled dialogs/menus; zustand only for client UI state. No REA conflict — RA-05 additionally rejects devtools hooks in `dist/` |
| 2026-11-22 | Register the public `RedisCache` as `IDistributedCache` instead of `AddStackExchangeRedisCache()`; health check has its own lazy connection | **Bug found by `ProblemSeederTests`:** `RedisCacheImpl` calls `GetService<HybridCache>()` on connect (client-name suffix only), and HybridCache's ctor connects to read tag state → re-entrant DI → **two HybridCache singletons** (always with `ConnectionMultiplexerFactory`, timing-dependent otherwise; reproduced in a bare `ServiceCollection`, stack-traced). Middleware (method injection) and handlers (ctor injection) got different instances, so invalidations missed → stale data up to 10 min. Pinned by `CachingTests` |
| 2026-11-22 | Own Redis/NATS health checks instead of `AspNetCore.HealthChecks.Redis/Nats`; NATS.Net 3.4.1 | The NATS package pins NATS.Net 2.x; own checks report a missing connection string as Unhealthy instead of throwing |
| 2026-11-22 | Redis/NATS removed from `appsettings.Development.json`; user-secrets only | Compose Redis/NATS require passwords, so the password-less dev values could never authenticate |
| 2026-11-22 | Integration tests run real Redis + NATS (Testcontainers) | `/health` and the L2 path behave as in production; caught the double-HybridCache bug |
| 2026-11-23 | `apps/web` lint/type stack: ESLint 9 + typescript-eslint `strictTypeChecked` + TypeScript **6.0** (create-vite 9 now ships oxlint + TS 7) | FE-12 names ESLint + jsx-a11y; `eslint-plugin-jsx-a11y` supports ESLint ≤ 9 and `typescript-eslint` TS < 6.1. Revisit when both catch up |
| 2026-11-23 | Monaco bundled from `monaco-editor` (`loader.config({ monaco })`, editor worker via `?worker`, only the C# grammar) instead of `@monaco-editor/react`'s jsDelivr default; `dompurify` pinned ≥ 3.4.18 via `overrides` | No third-party script at runtime (CSP/offline, RA-05 evidence stays local); Monaco 0.57 depends on a DOMPurify with open advisories |
| 2026-11-23 | `components.json` written by hand; shadcn CLI used only for `add` | The current CLI's `init` is preset-based (no `new-york`/Radix path non-interactively); without `lib/utils.ts` the CLI resolved `cn` to an unrelated npm package named `cn` — removed, `lib/utils.ts` added, imports fixed |
| 2026-11-23 | ClerkProvider inside the root route instead of around `RouterProvider` (guide 04 snippet) | Clerk gets `routerPush`/`routerReplace`, so sign-in steps navigate client-side; QueryClientProvider stays in `main.tsx` |
| 2026-11-23 | Clerk UI themed with `@clerk/themes` shadcn theme; unprefixed `--primary`, `--muted`, … mapped onto `--cb-*` in `apps/web/src/index.css` | Clerk's theme reads unprefixed shadcn vars, which `tokens.css` only exposes via `@theme inline`; same pairs as the bridge, so the measured contrast holds |
| 2026-11-23 | App shell in `src/app/` (RootLayout, AppLayout, AppHeader, NotFound, RouteError, MissingConfig); `Track`/`Difficulty` + `trackLabel` in `lib/domain.ts` | FE-02's tree has no home for layout; shared enum types can't live in component files (react-refresh) or a feature (components may not import features) |
| 2026-11-23 | Drafts persist under one zustand key `codebench-drafts` (slug → code), not `draft:{slug}` per key as the editor wireframe says | FE-15 / guide 04: `persist` with explicit `name` + `version`; one store, one migration path |
| 2026-11-23 | Catalog rows show title · track · difficulty · Free/Pro · tags; **no statement summary or budgets** (wireframe shows both) | `ProblemSummary` has neither field; adding them is an API-contract change (`summary`, budget hints) — left for a later slice rather than faked client-side |
| 2026-11-23 | Header has no Admin link yet | `/admin` arrives in 3A; a link to a 404 is worse than none |
| 2026-11-19 | `check-rules.ps1` XC-02 rewritten | It was vacuous: `Find` skips `#` lines and `tests/` wasn't scanned — an unjustified pragma in `BaseHandlerTest` had slipped through |

---

## Quick Health Check

```powershell
dotnet build CodeBench.slnx -c Release                    # compiles, 0 warnings?
dotnet test CodeBench.slnx                                # green? (Docker running)
powershell -File scripts/check-rules.ps1                  # source rulebook?
powershell -File scripts/rea-audit.ps1                    # artefact rulebook (REA)?
dotnet list package --vulnerable --include-transitive     # audit debt?
dotnet list package --outdated                            # drift?
docker compose -f deploy/docker-compose.yml --env-file deploy/.env ps   # stack healthy?
```

Then walk the PR checklist in `context/code_rules.md`.
