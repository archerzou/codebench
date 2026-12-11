import { useCallback, useEffect } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { useSession } from '@/lib/auth'
import type { SubmissionKind } from '@/lib/domain'
import { savePendingSubmit, signInPath, takePendingSubmit } from './pendingSubmit'
import { isFinal } from './types'
import { useSubmissionResult, useSubmitCode } from './useSubmission'

type GradingOptions = {
  problemId: string
  slug: string
  /** The code in the editor right now (read on click, not on every keystroke). */
  getCode: () => string
}

/**
 * Run / Submit for one problem (editor wireframe, results wireframe):
 * - Run → `POST /runs`, Submit → `POST /submissions`, then poll `GET /submissions/{id}` until final.
 * - The panel shows whichever was sent last (`submittedAt`), so no extra state mirrors the server's (FE-03).
 * - Signed-out Submit parks the code in `sessionStorage`, goes to sign-in, and is sent once on return (FE-07).
 */
export function useGrading({ problemId, slug, getCode }: GradingOptions) {
  const { isLoaded, isSignedIn } = useSession()
  const navigate = useNavigate()
  const { pathname } = useLocation()
  const run = useSubmitCode('runs')
  const submit = useSubmitCode('submissions')

  const latest = submit.submittedAt > run.submittedAt ? submit : run
  const kind: SubmissionKind | undefined = latest.submittedAt === 0 ? undefined : latest === submit ? 'submit' : 'run'
  const id = latest.data?.id
  const result = useSubmissionResult(id)

  // Busy until the last submission is final — also while its polling is failing: the job is still running server-side,
  // and starting another would replace it on screen (the panel's Retry refetches the same id).
  const waiting = id !== undefined && !(result.data !== undefined && isFinal(result.data.status))
  const busy = run.isPending || submit.isPending || waiting

  const signIn = useCallback(() => {
    void navigate(signInPath(pathname))
  }, [navigate, pathname])

  const start = useCallback(
    (next: SubmissionKind) => {
      if (busy) {
        return // buttons are disabled too; this guards the keyboard shortcuts (FE-07)
      }
      if (next === 'submit' && !isLoaded) {
        return // Clerk is still loading: "signed out" isn't known yet, so don't send a signed-in learner to sign-in
      }
      const code = getCode()
      if (next === 'submit' && !isSignedIn) {
        savePendingSubmit(slug, code)
        signIn()
        return
      }
      ;(next === 'submit' ? submit : run).mutate({ problemId, code })
    },
    [busy, getCode, isLoaded, isSignedIn, problemId, run, signIn, slug, submit],
  )

  // Back from sign-in with a parked Submit for this problem: send it once (taking it removes it, so a re-render or
  // StrictMode's second effect run finds nothing).
  const { mutate: submitCode } = submit
  useEffect(() => {
    if (!isLoaded || !isSignedIn) {
      return
    }
    const parked = takePendingSubmit(slug)
    if (parked !== undefined) {
      submitCode({ problemId, code: parked })
    }
  }, [isLoaded, isSignedIn, problemId, slug, submitCode])

  return {
    /** What was sent last, if anything. */
    kind,
    /** The request that created the submission (pending while sending; `error` = ApiError if rejected). */
    request: latest,
    /** The polled result. */
    result,
    busy,
    isSignedIn,
    /** Submit needs to know whether the learner is signed in; until Clerk has loaded it stays disabled. */
    sessionLoaded: isLoaded,
    run: () => {
      start('run')
    },
    submit: () => {
      start('submit')
    },
    /** Sends the current code again with the same kind (after "grading failed on our side"). */
    retry: () => {
      start(kind ?? 'run')
    },
    signIn,
  }
}

export type Grading = ReturnType<typeof useGrading>
