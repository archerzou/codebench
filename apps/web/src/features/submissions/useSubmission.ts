import { useMutation, useQuery } from '@tanstack/react-query'
import { useApi } from '@/lib/api'
import { createdSchema, isFinal, type SubmitTarget, submissionResultSchema } from './types'

/** Every 750 ms while Pending/Running (ADR 0004, FE-03). */
export const POLL_INTERVAL_MS = 750

export const submissionKeys = {
  detail: (id: string) => ['submission', id] as const,
}

export type SubmitCodeInput = { problemId: string; code: string }

/**
 * `POST /runs` (examples only) or `POST /submissions` (every test). Each call is a new attempt, so each sends a
 * fresh `Idempotency-Key` — a retried network request with the same key is deduplicated by the API (FE-07).
 */
export function useSubmitCode(target: SubmitTarget) {
  const api = useApi()
  return useMutation({
    mutationFn: (input: SubmitCodeInput) =>
      api(`/${target}`, createdSchema, {
        method: 'POST',
        body: input,
        headers: { 'Idempotency-Key': crypto.randomUUID() },
      }),
  })
}

/** `GET /submissions/{id}`, polled until the result is final. The result lives here only — never copied to a store. */
export function useSubmissionResult(id: string | undefined) {
  const api = useApi()
  return useQuery({
    queryKey: submissionKeys.detail(id ?? ''),
    enabled: id !== undefined,
    queryFn: ({ signal }) => api(`/submissions/${encodeURIComponent(id ?? '')}`, submissionResultSchema, { signal }),
    refetchInterval: (query) => {
      const status = query.state.data?.status
      return status !== undefined && isFinal(status) ? false : POLL_INTERVAL_MS
    },
    // A final result never changes; an in-flight one is refetched by the interval above.
    staleTime: Infinity,
  })
}
