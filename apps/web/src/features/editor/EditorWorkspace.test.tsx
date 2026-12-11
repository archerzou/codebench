import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { http, HttpResponse } from 'msw'
import { describe, expect, it, vi } from 'vitest'
import type { SubmissionResult } from '@/features/submissions/types'
import { detail } from '@/test/fixtures'
import { renderWithProviders } from '@/test/render'
import { API, server } from '@/test/server'
import { session } from '@/test/session'
import { EditorPage } from './EditorPage'

// Monaco needs a real browser; the grading flow around it is what this file covers (build plan 2.11).
vi.mock('./CodeEditor', () => ({
  CodeEditor: ({ initialCode }: { initialCode: string }) => <pre data-testid="code">{initialCode}</pre>,
}))

const SUBMISSION_ID = '0190a1b2-0000-7000-8000-000000000042'
const PENDING_KEY = 'codebench:pending-submit'
const SLOW = { timeout: 4000 } // polling runs every 750 ms

function result(overrides: Partial<SubmissionResult> = {}): SubmissionResult {
  return {
    id: SUBMISSION_ID,
    problemId: detail().id,
    problemVersion: 1,
    kind: 'run',
    status: 'graded',
    verdict: 'wrongAnswer',
    compilerOutput: null,
    createdAt: '2026-12-10T10:00:00Z',
    gradedAt: '2026-12-10T10:00:02Z',
    tests: [
      { name: 'Example', hidden: false, passed: true, elapsedMicros: 4, allocatedBytes: 0, message: null, details: { timeBudgetMs: null, allocBudgetBytes: null } },
      { name: 'Empty', hidden: false, passed: false, elapsedMicros: 11, allocatedBytes: 4200, message: 'Expected 0 but got -1.', details: { timeBudgetMs: 50, allocBudgetBytes: 1024 } },
      { name: 'hidden test 1', hidden: true, passed: false, elapsedMicros: 780, allocatedBytes: 0, message: 'Hidden test failed.', details: null },
    ],
    ...overrides,
  }
}

/** Problem + POST + a GET that answers `running` first, then each of `finals` in turn. Returns what was posted. */
function serve(target: 'runs' | 'submissions', ...finals: SubmissionResult[]) {
  const posted: { body: unknown; idempotencyKey: string | null }[] = []
  let polls = 0
  server.use(
    http.get(`${API}/problems/sum-of-evens`, () => HttpResponse.json(detail())),
    http.post(`${API}/${target}`, async ({ request }) => {
      posted.push({ body: await request.json(), idempotencyKey: request.headers.get('Idempotency-Key') })
      return HttpResponse.json({ id: SUBMISSION_ID }, { status: 202 })
    }),
    http.get(`${API}/submissions/${SUBMISSION_ID}`, () => {
      polls++
      if (polls === 1) {
        return HttpResponse.json(result({ status: 'running', verdict: null, tests: [], gradedAt: null }))
      }
      return HttpResponse.json(finals[Math.min(posted.length, finals.length) - 1] ?? result())
    }),
  )
  return posted
}

/** The desktop toolbar's button (the sticky mobile bar repeats it). */
function firstButton(name: RegExp): HTMLElement {
  return nth(screen.getAllByRole('button', { name }), 0)
}

function nth<T>(items: T[], index: number): T {
  const item = items[index]
  if (item === undefined) {
    throw new Error(`No item ${String(index)}`)
  }
  return item
}

const renderEditor = () => renderWithProviders(<EditorPage />, { url: '/problems/sum-of-evens', path: '/problems/:slug' })

async function ready() {
  await screen.findByRole('heading', { name: 'Sum of Evens', level: 1 })
  return screen.getByRole('region', { name: 'Results' })
}

describe('EditorWorkspace grading', () => {
  it('runs the examples, polls until graded and lists failing rows first', async () => {
    const posted = serve('runs', result())
    renderEditor()
    const panel = await ready()
    expect(within(panel).getByText(/Run checks your code against the examples/)).toBeInTheDocument()

    await userEvent.click(firstButton(/^Run/))

    // In flight: queued/running, both buttons disabled (FE-07).
    expect(await within(panel).findByText(/Running 2 tests…/)).toBeInTheDocument()
    for (const button of screen.getAllByRole('button', { name: /^(Run|Submit)/ })) {
      expect(button).toBeDisabled()
    }

    const status = within(panel).getByRole('status')
    await waitFor(() => {
      expect(status).toHaveTextContent('Wrong answer')
    }, SLOW)
    expect(status).toHaveTextContent('1/3 passed · 11 µs median')

    expect(posted).toEqual([{ body: { problemId: detail().id, code: detail().starterCode }, idempotencyKey: expect.any(String) as string }])

    const rows = within(within(panel).getByRole('list', { name: 'Test results' })).getAllByRole('listitem')
    expect(rows.map((row) => row.textContent)).toEqual([
      expect.stringContaining('Empty'),
      expect.stringContaining('hidden test 1'),
      expect.stringContaining('Example'),
    ])
    expect(rows[0]).toHaveTextContent('Expected 0 but got -1.')
    expect(rows[1]).toHaveTextContent('hidden')
    expect(rows[1]).toHaveTextContent('Hidden test failed.')
    expect(within(nth(rows, 0)).getByRole('meter', { name: 'Allocations, Empty' })).toHaveAttribute('aria-valuetext', '4.1 KB / 1 KB, over budget')
    expect(within(nth(rows, 0)).getByRole('meter', { name: 'Time, Empty' })).toHaveAttribute('aria-valuetext', expect.stringMatching(/^11 µs \/ 50.000 µs, within budget$/) as string)

    for (const button of screen.getAllByRole('button', { name: /^(Run|Submit)/ })) {
      expect(button).toBeEnabled()
    }
  })

  it('sends a fresh Idempotency-Key with every click', async () => {
    const posted = serve('runs', result(), result())
    renderEditor()
    const panel = await ready()

    await userEvent.click(firstButton(/^Run/))
    await waitFor(() => {
      expect(within(panel).getByRole('status')).toHaveTextContent('Wrong answer')
    }, SLOW)
    await userEvent.click(firstButton(/^Run/))
    await waitFor(() => {
      expect(posted).toHaveLength(2)
    })

    expect(posted[0]?.idempotencyKey).not.toBe(posted[1]?.idempotencyKey)
  })

  it('lists compile errors with their positions', async () => {
    serve(
      'runs',
      result({
        verdict: 'compileError',
        tests: [],
        compilerOutput: "(3,9): error CS0165: Use of unassigned local variable 's'\nerror CS7036: No method SumOfEvens",
      }),
    )
    renderEditor()
    const panel = await ready()

    await userEvent.click(firstButton(/^Run/))

    const errors = await within(panel).findByRole('list', { name: 'Compiler errors' }, SLOW)
    expect(within(panel).getByRole('status')).toHaveTextContent('Compile error2 errors')
    expect(within(errors).getByRole('button', { name: /Line 3, col 9 — CS0165 Use of unassigned local variable 's'/ })).toBeInTheDocument()
    expect(within(errors).getByText('CS7036 No method SumOfEvens')).toBeInTheDocument()
  })

  it('submits every test when signed in', async () => {
    session.signedIn = true
    const posted = serve('submissions', result({ kind: 'submit', verdict: 'accepted', tests: result().tests.map((t) => ({ ...t, passed: true, message: null })) }))
    renderEditor()
    const panel = await ready()

    await userEvent.click(firstButton(/^Submit/))

    expect(await within(panel).findByText(/Running 4 tests…/)).toBeInTheDocument() // 2 examples + 2 hidden
    await waitFor(() => {
      expect(within(panel).getByRole('status')).toHaveTextContent('SubmitAccepted3/3 passed')
    }, SLOW)
    expect(posted).toHaveLength(1)
  })

  it('parks a signed-out Submit in sessionStorage and goes to sign-in', async () => {
    const posted = serve('submissions', result())
    const { router } = renderEditor()
    await ready()

    await userEvent.click(firstButton(/^Submit/))

    expect(posted).toHaveLength(0)
    expect(JSON.parse(sessionStorage.getItem(PENDING_KEY) ?? 'null')).toEqual({ slug: 'sum-of-evens', code: detail().starterCode })
    expect(router.state.location.pathname).toBe('/sign-in')
    expect(router.state.location.search).toBe('?redirect_url=%2Fproblems%2Fsum-of-evens')
    sessionStorage.clear()
  })

  it('submits the parked code once after signing in', async () => {
    session.signedIn = true
    sessionStorage.setItem(PENDING_KEY, JSON.stringify({ slug: 'sum-of-evens', code: '// parked code' }))
    const posted = serve('submissions', result({ kind: 'submit' }))
    renderEditor()
    const panel = await ready()

    await waitFor(() => {
      expect(within(panel).getByRole('status')).toHaveTextContent('Wrong answer')
    }, SLOW)
    expect(posted).toEqual([{ body: { problemId: detail().id, code: '// parked code' }, idempotencyKey: expect.any(String) as string }])
    expect(sessionStorage.getItem(PENDING_KEY)).toBeNull()
  })

  it('leaves another problem’s parked code alone', async () => {
    session.signedIn = true
    sessionStorage.setItem(PENDING_KEY, JSON.stringify({ slug: 'top-k-words', code: '// other' }))
    const posted = serve('submissions', result())
    renderEditor()
    await ready()

    expect(posted).toHaveLength(0)
    expect(sessionStorage.getItem(PENDING_KEY)).not.toBeNull()
    sessionStorage.clear()
  })

  it('shows why a request was rejected (409 too many in flight)', async () => {
    session.signedIn = true
    server.use(
      http.get(`${API}/problems/sum-of-evens`, () => HttpResponse.json(detail())),
      http.post(`${API}/submissions`, () =>
        HttpResponse.json(
          { title: 'Submissions.TooManyInFlight', status: 409, detail: 'You already have 2 submissions being graded.' },
          { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    renderEditor()
    const panel = await ready()

    await userEvent.click(firstButton(/^Submit/))

    const alert = await within(panel).findByRole('alert')
    expect(alert).toHaveTextContent('Submissions.TooManyInFlight')
    expect(alert).toHaveTextContent('You already have 2 submissions being graded.')
  })

  it('offers sign-in when a signed-out Run is refused (401)', async () => {
    server.use(
      http.get(`${API}/problems/sum-of-evens`, () => HttpResponse.json(detail({ isFree: false }))),
      http.post(`${API}/runs`, () =>
        HttpResponse.json(
          { title: 'Submissions.SignInRequired', status: 401, detail: 'Sign in to run code against this problem.' },
          { status: 401, headers: { 'Content-Type': 'application/problem+json' } },
        ),
      ),
    )
    const { router } = renderEditor()
    const panel = await ready()

    await userEvent.click(firstButton(/^Run/))
    const signIn = await within(panel).findByRole('button', { name: 'Sign in' })
    expect(within(panel).getByText('Sign in to run code against this problem.')).toBeInTheDocument() // ApiError.detail
    await userEvent.click(signIn)

    expect(router.state.location.pathname).toBe('/sign-in')
  })

  it('says grading failed on our side and retries with the same kind', async () => {
    const posted = serve('runs', result({ status: 'failed', verdict: null, tests: [] }), result({ verdict: 'accepted' }))
    renderEditor()
    const panel = await ready()

    await userEvent.click(firstButton(/^Run/))
    expect(await within(panel).findByText(/Grading failed on our side/, {}, SLOW)).toBeInTheDocument()

    await userEvent.click(within(panel).getByRole('button', { name: 'Retry' }))

    await waitFor(() => {
      expect(posted).toHaveLength(2)
    })
  })

  it('keeps the submission active while polling fails, until Retry gets the result', async () => {
    let polls = 0
    server.use(
      http.get(`${API}/problems/sum-of-evens`, () => HttpResponse.json(detail())),
      http.post(`${API}/runs`, () => HttpResponse.json({ id: SUBMISSION_ID }, { status: 202 })),
      http.get(`${API}/submissions/${SUBMISSION_ID}`, () => {
        polls++
        return polls === 1
          ? HttpResponse.json({ title: 'Server.Unavailable', status: 503 }, { status: 503, headers: { 'Content-Type': 'application/problem+json' } })
          : HttpResponse.json(result())
      }),
    )
    renderEditor()
    const panel = await ready()

    await userEvent.click(firstButton(/^Run/))
    const alert = await within(panel).findByRole('alert')

    // The job may still be running server-side: starting another would hide its result.
    expect(alert).toHaveTextContent('Server.Unavailable')
    for (const button of screen.getAllByRole('button', { name: /^(Run|Submit)/ })) {
      expect(button).toBeDisabled()
    }

    await userEvent.click(within(alert).getByRole('button', { name: 'Retry' }))

    await waitFor(() => {
      expect(within(panel).getByRole('status')).toHaveTextContent('Wrong answer')
    }, SLOW)
    expect(firstButton(/^Submit/)).toBeEnabled()
  })

  it('does not treat a still-loading session as signed out', async () => {
    session.loaded = false
    const posted = serve('submissions', result())
    const { router } = renderEditor()
    await ready()

    expect(firstButton(/^Submit/)).toBeDisabled()
    expect(firstButton(/^Run/)).toBeEnabled()
    fireEvent.keyDown(document.body, { key: 'Enter', ctrlKey: true, shiftKey: true })

    expect(router.state.location.pathname).toBe('/problems/sum-of-evens')
    expect(sessionStorage.getItem(PENDING_KEY)).toBeNull()
    expect(posted).toHaveLength(0)
  })

  it('runs with Ctrl+Enter from anywhere on the page', async () => {
    const posted = serve('runs', result())
    renderEditor()
    await ready()

    fireEvent.keyDown(document.body, { key: 'Enter', ctrlKey: true })

    await waitFor(() => {
      expect(posted).toHaveLength(1)
    })
  })
})
