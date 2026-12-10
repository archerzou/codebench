import { z } from 'zod'
import type { SubmissionKind, SubmissionStatus, Verdict } from '@/lib/domain'

/** Response shapes from docs/api-contract.md (`SubmissionResult`), parsed at the edge (FE-06). */

export const kindSchema = z.enum(['run', 'submit'] as const satisfies readonly SubmissionKind[])
export const statusSchema = z.enum(['pending', 'running', 'graded', 'failed'] as const satisfies readonly SubmissionStatus[])
export const verdictSchema = z.enum([
  'accepted',
  'wrongAnswer',
  'compileError',
  'timeout',
  'budgetExceeded',
  'internalError',
] as const satisfies readonly Verdict[])

export const testResultSchema = z.object({
  name: z.string(),
  hidden: z.boolean(),
  passed: z.boolean(),
  elapsedMicros: z.number(),
  allocatedBytes: z.number(),
  message: z.string().nullish(),
  /** Grader-specific; always null for hidden tests (QY-04). Read through `budgetsOf`, never trusted blindly. */
  details: z.unknown().optional(),
})

export const submissionResultSchema = z.object({
  id: z.string(),
  problemId: z.string(),
  problemVersion: z.number().int(),
  kind: kindSchema,
  status: statusSchema,
  verdict: verdictSchema.nullish(),
  compilerOutput: z.string().nullish(),
  createdAt: z.string(),
  gradedAt: z.string().nullish(),
  tests: z.array(testResultSchema),
})

/** `202 { id }` from `POST /runs` and `POST /submissions`. */
export const createdSchema = z.object({ id: z.string() })

/** The algorithms grader's per-test details: the budgets this test is held to (and, when they fit, the values). */
const budgetDetailsSchema = z.looseObject({
  timeBudgetMs: z.number().nullish(),
  allocBudgetBytes: z.number().nullish(),
})

export type TestBudgets = { timeMicros?: number; allocBytes?: number }

/** Budgets of one result row; empty for hidden tests and for graders that don't send them. */
export function budgetsOf(details: unknown): TestBudgets {
  const parsed = budgetDetailsSchema.safeParse(details)
  if (!parsed.success) {
    return {}
  }
  const { timeBudgetMs, allocBudgetBytes } = parsed.data
  return {
    timeMicros: timeBudgetMs == null ? undefined : timeBudgetMs * 1000,
    allocBytes: allocBudgetBytes ?? undefined,
  }
}

/** Polling stops here (FE-03). */
export function isFinal(status: SubmissionStatus): boolean {
  return status === 'graded' || status === 'failed'
}

export type SubmissionResult = z.infer<typeof submissionResultSchema>
export type TestResult = z.infer<typeof testResultSchema>
/** The URL segment of each kind: `POST /runs`, `POST /submissions`. */
export type SubmitTarget = 'runs' | 'submissions'
