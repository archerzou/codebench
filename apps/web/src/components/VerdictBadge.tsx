import type { LucideIcon } from 'lucide-react'
import { Braces, CircleCheck, CircleX, Info, LoaderCircle, Timer, TriangleAlert } from 'lucide-react'
import { Badge } from '@/components/Badge'
import type { SubmissionStatus, Verdict } from '@/lib/domain'
import { cn } from '@/lib/utils'

/** The two in-flight statuses (the API's `pending` / `running`). */
export type PendingStatus = Extract<SubmissionStatus, 'pending' | 'running'>

type VerdictBadgeProps = ({ verdict: Verdict; status?: never } | { status: PendingStatus; verdict?: never }) & {
  className?: string
}

type Look = { label: string; icon: LucideIcon; tone: 'pass' | 'fail' | 'warn' | 'neutral' }

/** Keyed by the API enum (camelCase on the wire, docs/api-contract.md). */
const verdicts: Record<Verdict, Look> = {
  accepted: { label: 'Accepted', icon: CircleCheck, tone: 'pass' },
  wrongAnswer: { label: 'Wrong answer', icon: CircleX, tone: 'fail' },
  compileError: { label: 'Compile error', icon: Braces, tone: 'fail' },
  timeout: { label: 'Timeout', icon: Timer, tone: 'warn' },
  budgetExceeded: { label: 'Budget exceeded', icon: TriangleAlert, tone: 'warn' },
  internalError: { label: 'Internal error', icon: Info, tone: 'neutral' },
}

const pending: Record<PendingStatus, string> = { pending: 'Queued', running: 'Running' }

/** Icon + word for every verdict — colour is never the only signal (FE-10). */
export function VerdictBadge(props: VerdictBadgeProps) {
  if (props.status !== undefined) {
    return (
      <Badge tone="neutral" className={props.className}>
        <LoaderCircle aria-hidden="true" className="animate-spin" />
        {pending[props.status]}
      </Badge>
    )
  }

  const look = verdicts[props.verdict]
  const Icon = look.icon
  return (
    <Badge tone={look.tone} className={cn(props.className)}>
      <Icon aria-hidden="true" />
      {look.label}
    </Badge>
  )
}
