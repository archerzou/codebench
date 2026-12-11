/**
 * Signed-out Submit (FE-07): the code waits in `sessionStorage` (gone with the tab, never `localStorage`) while the
 * learner signs in, and is submitted once on return. One entry; a newer Submit replaces it.
 */
export const PENDING_SUBMIT_KEY = 'codebench:pending-submit'

type PendingSubmit = { slug: string; code: string }

export function savePendingSubmit(slug: string, code: string): void {
  sessionStorage.setItem(PENDING_SUBMIT_KEY, JSON.stringify({ slug, code } satisfies PendingSubmit))
}

/** Returns and removes the stored code if it belongs to `slug`; another problem's entry is left alone. */
export function takePendingSubmit(slug: string): string | undefined {
  const raw = sessionStorage.getItem(PENDING_SUBMIT_KEY)
  if (raw === null) {
    return undefined
  }

  let pending: unknown
  try {
    pending = JSON.parse(raw)
  } catch {
    sessionStorage.removeItem(PENDING_SUBMIT_KEY)
    return undefined
  }

  if (!isPendingSubmit(pending)) {
    sessionStorage.removeItem(PENDING_SUBMIT_KEY)
    return undefined
  }
  if (pending.slug !== slug) {
    return undefined
  }

  sessionStorage.removeItem(PENDING_SUBMIT_KEY)
  return pending.code
}

function isPendingSubmit(value: unknown): value is PendingSubmit {
  return (
    typeof value === 'object' &&
    value !== null &&
    'slug' in value &&
    'code' in value &&
    typeof value.slug === 'string' &&
    typeof value.code === 'string'
  )
}

/** Clerk's sign-in returns here afterwards (`redirect_url`, a path on this origin). */
export function signInPath(returnTo: string): string {
  return `/sign-in?redirect_url=${encodeURIComponent(returnTo)}`
}
