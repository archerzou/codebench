import { type ReactNode, useId, useState } from 'react'
import { ChevronDown, ChevronUp, Info, LogIn, RotateCw } from 'lucide-react'
import { Button } from '@/components/Button'
import { ErrorBanner } from '@/components/ErrorBanner'
import { Kbd } from '@/components/Kbd'
import { VerdictBadge } from '@/components/VerdictBadge'
import { ApiError } from '@/lib/api'
import type { SubmissionKind } from '@/lib/domain'
import { formatMicros } from '@/lib/format'
import { countErrors, type Diagnostic, parseDiagnostics } from './diagnostics'
import { isMac } from './useGradingShortcuts'
import { TestResultRow } from './TestResultRow'
import type { SubmissionResult } from './types'
import type { Grading } from './useGrading'

type ResultsPanelProps = {
  grading: Grading
  /** How many tests each kind runs: Run = the examples, Submit = examples + hidden. */
  testCount: Record<SubmissionKind, number>
  timeoutSeconds: number
  /** Moves the editor cursor to a diagnostic. */
  onJumpTo: (diagnostic: Diagnostic) => void
}

const mod = isMac ? '⌘' : 'Ctrl'
const kindLabel: Record<SubmissionKind, string> = { run: 'Run', submit: 'Submit' }

function median(values: number[]): number {
  const sorted = [...values].sort((a, b) => a - b)
  const middle = Math.floor(sorted.length / 2)
  if (sorted.length === 0) return 0
  return sorted.length % 2 === 1 ? (sorted[middle] ?? 0) : ((sorted[middle - 1] ?? 0) + (sorted[middle] ?? 0)) / 2
}

/**
 * The results drawer under the editor (docs/design/wireframes/results.md). The status line is the live region
 * (`role="status"`, polite): it announces "Queued", "Running 7 tests…", then the verdict and counts — the rows
 * below aren't re-read on every poll (FE-10).
 */
export function ResultsPanel({ grading, testCount, timeoutSeconds, onJumpTo }: ResultsPanelProps) {
  const [open, setOpen] = useState(true)
  const bodyId = useId()
  const { status, details } = describe(grading, testCount, timeoutSeconds, onJumpTo)

  return (
    <section aria-labelledby={`${bodyId}-title`} className="flex max-h-[35%] min-h-0 flex-col border-t bg-surface max-editor:max-h-none">
      <div className="flex min-h-10 items-center justify-between gap-2 border-b px-3 py-1.5">
        <div className="flex min-w-0 flex-wrap items-center gap-x-3 gap-y-1">
          <h2 id={`${bodyId}-title`} className="text-sm font-medium text-ink">
            Results
          </h2>
          <div role="status" aria-live="polite" className="flex min-w-0 flex-wrap items-center gap-2 text-sm text-ink-muted">
            {grading.kind && <span className="text-ink">{kindLabel[grading.kind]}</span>}
            {status}
          </div>
        </div>
        <Button
          variant="ghost"
          size="sm"
          aria-expanded={open}
          aria-controls={bodyId}
          onClick={() => {
            setOpen((value) => !value)
          }}
        >
          {open ? <ChevronDown aria-hidden="true" /> : <ChevronUp aria-hidden="true" />}
          {open ? 'Hide' : 'Show'}
        </Button>
      </div>
      <div id={bodyId} hidden={!open} className="min-h-0 overflow-y-auto">
        {details}
      </div>
    </section>
  )
}

type Described = { status: ReactNode; details?: ReactNode }

function describe(
  grading: Grading,
  testCount: Record<SubmissionKind, number>,
  timeoutSeconds: number,
  onJumpTo: (diagnostic: Diagnostic) => void,
): Described {
  const { kind, request, result } = grading

  if (kind === undefined) {
    return {
      status: <span>Nothing run yet</span>,
      details: (
        <div className="space-y-2 p-3 text-sm text-ink-muted">
          <p>Run checks your code against the examples. Submit runs every test, including hidden ones.</p>
          <p className="flex flex-wrap items-center gap-x-4 gap-y-1">
            <span className="inline-flex items-center gap-1.5">
              Run <Kbd keys={[mod, 'Enter']} />
            </span>
            <span className="inline-flex items-center gap-1.5">
              Submit <Kbd keys={[mod, 'Shift', 'Enter']} />
            </span>
          </p>
        </div>
      ),
    }
  }

  if (request.isPending) {
    return { status: <Pending status="pending" text="Sending your code…" /> }
  }

  if (request.error) {
    if (request.error instanceof ApiError && request.error.isUnauthorized) {
      return {
        status: <span>Sign in required</span>,
        details: (
          <div className="flex flex-wrap items-center gap-3 p-3 text-sm text-ink">
            {/* The API's sentence when it sends one (FE: errors render ApiError.detail); ours as the fallback. */}
            <p>{request.error.detail ?? 'Sign in to run this problem.'}</p>
            <Button variant="secondary" size="sm" onClick={grading.signIn}>
              <LogIn aria-hidden="true" />
              Sign in
            </Button>
          </div>
        ),
      }
    }
    return { status: <span>Not sent</span>, details: <ErrorBanner error={request.error} className="m-3" /> }
  }

  if (result.isError) {
    return {
      status: <span>Couldn&apos;t load the result</span>,
      details: (
        <ErrorBanner
          error={result.error}
          className="m-3"
          retrying={result.isFetching}
          onRetry={() => {
            void result.refetch()
          }}
        />
      ),
    }
  }

  const data = result.data
  if (data === undefined || data.status === 'pending') {
    return { status: <Pending status="pending" text="Waiting for a grader…" /> }
  }
  if (data.status === 'running') {
    const count = testCount[kind]
    return { status: <Pending status="running" text={`Running ${String(count)} ${count === 1 ? 'test' : 'tests'}…`} /> }
  }

  if (data.status === 'failed' || data.verdict == null || data.verdict === 'internalError') {
    return {
      status: <VerdictBadge verdict="internalError" />,
      details: (
        <div className="flex flex-wrap items-start gap-3 p-3 text-sm">
          <Info aria-hidden="true" className="mt-0.5 size-4 shrink-0 text-ink-muted" />
          <p className="flex-1 text-ink">Grading failed on our side. Your code wasn&apos;t judged — try again.</p>
          <Button variant="secondary" size="sm" onClick={grading.retry}>
            <RotateCw aria-hidden="true" />
            Retry
          </Button>
        </div>
      ),
    }
  }

  if (data.verdict === 'compileError') {
    const diagnostics = parseDiagnostics(data.compilerOutput)
    const errors = countErrors(diagnostics)
    return {
      status: (
        <>
          <VerdictBadge verdict="compileError" />
          <span>
            {errors} {errors === 1 ? 'error' : 'errors'}
          </span>
        </>
      ),
      details: <Diagnostics diagnostics={diagnostics} onJumpTo={onJumpTo} />,
    }
  }

  return graded(data, timeoutSeconds)
}

function graded(data: SubmissionResult, timeoutSeconds: number): Described {
  const verdict = data.verdict ?? 'internalError'
  const tests = data.tests
  if (tests.length === 0) {
    const message = data.compilerOutput ?? (verdict === 'timeout' ? `Your code ran longer than ${String(timeoutSeconds)} s.` : undefined)
    return {
      status: <VerdictBadge verdict={verdict} />,
      details: message && <p className="p-3 font-mono text-xs whitespace-pre-wrap text-ink">{message}</p>,
    }
  }

  const passed = tests.filter((t) => t.passed).length
  // Failing rows first; otherwise the API's problem order (a stable sort keeps it).
  const ordered = [...tests].sort((a, b) => Number(a.passed) - Number(b.passed))
  return {
    status: (
      <>
        <VerdictBadge verdict={verdict} />
        <span className="tabular">
          {passed}/{tests.length} passed · {formatMicros(median(tests.map((t) => t.elapsedMicros)))} median
        </span>
      </>
    ),
    details: (
      <>
        {data.compilerOutput && <p className="px-3 pt-3 font-mono text-xs whitespace-pre-wrap text-ink">{data.compilerOutput}</p>}
        <ul aria-label="Test results" className="divide-y">
          {ordered.map((test) => (
            <TestResultRow key={`${test.hidden ? 'h' : 'v'}:${test.name}`} test={test} />
          ))}
        </ul>
      </>
    ),
  }
}

function Pending({ status, text }: { status: 'pending' | 'running'; text: string }) {
  return (
    <>
      <VerdictBadge status={status} />
      <span>{text}</span>
    </>
  )
}

function Diagnostics({ diagnostics, onJumpTo }: { diagnostics: Diagnostic[]; onJumpTo: (diagnostic: Diagnostic) => void }) {
  return (
    <ul aria-label="Compiler errors" className="divide-y">
      {diagnostics.map((diagnostic, index) => {
        const text = `${diagnostic.code ? `${diagnostic.code} ` : ''}${diagnostic.message}`
        return (
          // Diagnostics have no id and never reorder, so the index is a stable key.
          <li key={index} className="px-3 py-1.5">
            {diagnostic.line === undefined ? (
              <p className="font-mono text-xs text-ink">{text}</p>
            ) : (
              <button
                type="button"
                className="w-full rounded-sm text-left font-mono text-xs text-ink hover:bg-surface-sunken focus-visible:outline-2 focus-visible:outline-accent"
                onClick={() => {
                  onJumpTo(diagnostic)
                }}
              >
                <span className="text-fail">
                  Line {diagnostic.line}, col {diagnostic.column ?? 1}
                </span>{' '}
                — {text}
              </button>
            )}
          </li>
        )
      })}
    </ul>
  )
}
