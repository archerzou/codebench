# Wireframe — results panel (editor, build plan 2.11)

Low fidelity. The panel sits under Monaco in the code column of the editor
([editor wireframe](editor.md)). Data: `POST /runs` or `POST /submissions` → `202 { id }`, then
`GET /submissions/{id}` polled every 750 ms until `status` is `graded` or `failed` (FE-03, ADR 0004).
The header's status line (`role="status"`, `aria-live="polite"`) is the live region (FE-10). It announces
"Queued", "Running 7 tests…", then the verdict and counts. The rows sit outside it, so they aren't re-read on
every poll. Every verdict is an icon plus a word, never colour alone.

## Anatomy (≥ 72 rem; the drawer takes ≤ 35 % of the column height and scrolls)

```text
├──────────────────────────────────────────────────────────────────────────────────────┤
│ Results   Submit · ✗ Wrong answer · 5/7 passed · 412 µs median           [ ˅ Hide ]  │  header: kind · VerdictBadge · counts
│ ──────────────────────────────────────────────────────────────────────────────────── │
│ ✗ mixed signs          11 µs  [■■□□□□] 11 µs / 50 ms     0 B  [□□□□□□] 0 B / 1 KB   │  failing rows first
│     Expected 6 but got -1.                                                            │  visible test: worker message
│ ✗ hidden test 2        780 µs                                      hidden            │  hidden: name, ✓/✗, timings,
│     Hidden test failed.                                                               │  the fixed message only (QY-04)
│ ✓ empty array           3 µs  [■□□□□□]  3 µs / 50 ms     0 B  [□□□□□□] 0 B / 1 KB    │  BudgetBar per budget the test has
│ ✓ example               4 µs                             0 B                          │  no budget → plain numbers
│ ✓ hidden test 1        41 µs                                       hidden            │
├──────────────────────────────────────────────────────────────────────────────────────┤
```

- Row: pass/fail icon + the words "passed"/"failed" for screen readers, name, elapsed µs, allocated bytes.
  A test with `details.timeBudgetMs` or `details.allocBudgetBytes` shows a `BudgetBar` for each one; over budget is
  red and reads "over budget".
- Visible tests show the worker's message (e.g. `Expected 6 but got -1.`). Hidden tests show "hidden" and at most
  "Hidden test failed." — never args, expected or actual values.
- Order: failing rows first, then in problem order (the API returns problem order).
- Header summary: `n/m passed` and the median elapsed time across tests. Kind is "Run" (examples only) or
  "Submit" (every test).

## < 72 rem

Same panel stacked under the editor, above the sticky Run/Submit bar. Full width, no height cap.

## States

| State | Panel body |
| --- | --- |
| Idle (nothing run yet) | "Run checks your code against the examples. Submit runs every test, including hidden ones." + the shortcuts (`Kbd`) |
| Sending (mutation pending) | `VerdictBadge` Queued · "Sending your code…"; Run and Submit disabled (FE-07) |
| Pending | `VerdictBadge` Queued · "Waiting for a grader…" |
| Running | `VerdictBadge` Running · "Running 7 tests…" (Run: visible count; Submit: visible + hidden) |
| Compile error | `VerdictBadge` Compile error · one button per diagnostic `Line 12, col 9 — CS0165 Use of unassigned…`. Clicking one moves the cursor there. The same diagnostics are Monaco markers (red squiggles). A line without a position (e.g. a missing method) is plain text. |
| Graded | Header summary + rows as above |
| Timeout / Budget exceeded with no rows | Badge + the runner's message (e.g. "Killed: the program exceeded the 256 MB memory limit.") or "Your code ran longer than {n} s." |
| Failed (ours) / InternalError | ⓘ "Grading failed on our side. Your code wasn't judged — try again." + Retry (resends the current code with the same kind) |
| Request rejected | `ErrorBanner` with the ProblemDetails `title`/`detail`: 409 `Submissions.TooManyInFlight`, 429 rate limit, 400 validation (e.g. empty code) |
| Signed out, Run on a Pro problem (401) | "Sign in to run this problem." + Sign in button (same flow as Submit) |
| Polling error | `ErrorBanner` + Retry (refetches the same id; the job keeps running server-side) |

## Signed-out Submit (FE-07)

1. Submit while signed out stores `{ slug, code }` in `sessionStorage` (`codebench:pending-submit`). This never
   goes to `localStorage`: it is gone with the tab.
2. Navigate to `/sign-in?redirect_url=/problems/{slug}`. Clerk returns to the problem after sign-in.
3. Back on the editor, signed in: the stored entry for **this** slug is taken (removed) and submitted once. The
   panel shows it like any other Submit.

## Keyboard

- Ctrl/Cmd+Enter = Run, Ctrl/Cmd+Shift+Enter = Submit. Both work inside Monaco (editor commands) and anywhere
  else on the page. Shown with `Kbd`; the buttons carry `aria-keyshortcuts`.
- Diagnostics are buttons. Enter on one focuses the editor at that line and column.
