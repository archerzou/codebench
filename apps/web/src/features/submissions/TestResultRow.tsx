import { CircleCheck, CircleX, EyeOff } from 'lucide-react'
import { BudgetBar } from '@/components/BudgetBar'
import { formatBytes, formatMicros } from '@/lib/format'
import { cn } from '@/lib/utils'
import { budgetsOf, type TestResult } from './types'

type TestResultRowProps = {
  test: TestResult
}

/**
 * One test: ✓/✗ + the word, name, time and allocations — as a `BudgetBar` when the test has that budget, else the
 * plain number. Hidden tests show only what the API sends for them: name, pass/fail, timings, "Hidden test failed."
 */
export function TestResultRow({ test }: TestResultRowProps) {
  const budgets = budgetsOf(test.details)
  const Icon = test.passed ? CircleCheck : CircleX

  return (
    <li className="grid gap-x-4 gap-y-1 px-3 py-2 sm:grid-cols-[minmax(10rem,1fr)_auto_auto] sm:items-center">
      <span className="flex min-w-0 items-center gap-2">
        <Icon aria-hidden="true" className={cn('size-4 shrink-0', test.passed ? 'text-pass' : 'text-fail')} />
        <span className="sr-only">{test.passed ? 'Passed:' : 'Failed:'}</span>
        <span className="truncate text-sm text-ink">{test.name}</span>
        {test.hidden && (
          <span className="inline-flex items-center gap-1 text-xs text-ink-muted">
            <EyeOff aria-hidden="true" className="size-3" />
            hidden
          </span>
        )}
      </span>

      {budgets.timeMicros === undefined ? (
        <span className="tabular text-xs text-ink-muted">{formatMicros(test.elapsedMicros)}</span>
      ) : (
        <BudgetBar used={test.elapsedMicros} budget={budgets.timeMicros} unit="µs" label={`Time, ${test.name}`} />
      )}

      {budgets.allocBytes === undefined ? (
        <span className="tabular text-xs text-ink-muted">{formatBytes(test.allocatedBytes)}</span>
      ) : (
        <BudgetBar used={test.allocatedBytes} budget={budgets.allocBytes} unit="B" label={`Allocations, ${test.name}`} />
      )}

      {test.message && (
        <p className="font-mono text-xs whitespace-pre-wrap text-ink-muted sm:col-span-3">{test.message}</p>
      )}
    </li>
  )
}
