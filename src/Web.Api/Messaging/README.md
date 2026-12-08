# Messaging (NATS JetStream)

Phase 2. Infrastructure for the grading pipeline; not a feature, so it lives outside `Features/`.
See [docs/guide/02-backend-api.md](../../../docs/guide/02-backend-api.md) §6–7 and doc 09 (problem bundles).

- `OutboxMessage` entity ✅ (2.1) — written in the same `SaveChangesAsync` as the `Submission` (MQ-01); its EF
  configuration lives with all the others in `Database/Configurations/` (DM-03).
- `OutboxPublisher` ✅ (2.5) — `BackgroundService`, one transaction per batch with `FOR UPDATE SKIP LOCKED`, publishes
  with `MsgId` = outbox id, stores errors on the row; rows the broker rejects back off (`next_attempt_at`) so they can't
  starve the rest; `Outbox:Enabled` (`OutboxOptions`) turns the loop off. Submissions whose result never arrives are
  failed by `BackgroundJobs/StaleSubmissionsBackgroundService` (> 15 min).
- `GradeResultConsumer` ✅ (2.6) — durable `api-results` on stream `RESULTS`; acks after `GradeResultRecorder` saved
  verdict + test results + progress in one transaction; idempotent (already final → ack); malformed → terminated.
- `JetStreamSetup` ✅ (2.3) — creates streams `JOBS` / `RESULTS` and the `problem-bundles` object store in the
  background at startup (idempotent, retries until NATS is reachable). `NatsExtensions` registers the one `NatsClient`.
- `ProblemBundlePublisher` ✅ (2.4) — writes `{slug}/v{version}` (`Contracts.ProblemBundle`), never overwrites; called by
  the seeder and (3A) `PublishProblem`. `ProblemBundleBackfill` writes missing bundles at start; `StartupRetry` is the
  shared retry loop for NATS-dependent start-up work.

Message records live in `src/Contracts` (`CodeBench.Contracts`), never here.
