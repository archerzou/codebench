import { Play, Send } from 'lucide-react'
import { Button } from '@/components/Button'
import { Kbd } from '@/components/Kbd'
import { isMac } from './useGradingShortcuts'
import type { Grading } from './useGrading'

type RunSubmitButtonsProps = {
  grading: Grading
  /** Show the keyboard hints (desktop toolbar); the sticky mobile bar hides them. */
  showShortcuts?: boolean
}

const mod = isMac ? '⌘' : 'Ctrl'

/** Run (examples) and Submit (every test). Disabled while a request is sent or a result is still coming (FE-07). */
export function RunSubmitButtons({ grading, showShortcuts = false }: RunSubmitButtonsProps) {
  const sending = grading.request.isPending
  return (
    <div className="flex items-center gap-2">
      <Button
        variant="secondary"
        size="sm"
        onClick={grading.run}
        disabled={grading.busy}
        loading={sending && grading.kind === 'run'}
        aria-keyshortcuts="Control+Enter Meta+Enter"
      >
        <Play aria-hidden="true" />
        Run
        {showShortcuts && <Kbd keys={[mod, 'Enter']} className="ml-1" />}
      </Button>
      <Button
        variant="primary"
        size="sm"
        onClick={grading.submit}
        disabled={grading.busy || !grading.sessionLoaded}
        loading={sending && grading.kind === 'submit'}
        aria-keyshortcuts="Control+Shift+Enter Meta+Shift+Enter"
      >
        <Send aria-hidden="true" />
        Submit
        {showShortcuts && <Kbd keys={[mod, 'Shift', 'Enter']} className="ml-1" />}
      </Button>
    </div>
  )
}
