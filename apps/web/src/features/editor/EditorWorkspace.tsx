import { type ReactNode, useCallback, useMemo, useRef } from 'react'
import { FileCode2 } from 'lucide-react'
import type { ProblemDetail } from '@/features/problems'
import {
  type Diagnostic,
  parseDiagnostics,
  ResultsPanel,
  RunSubmitButtons,
  useGrading,
  useGradingShortcuts,
} from '@/features/submissions'
import { useEditorLayoutStore } from '@/stores/useEditorLayoutStore'
import { CodeEditor, type CodeEditorHandle } from './CodeEditor'
import { ResetDialog } from './ResetDialog'
import { SplitHandle } from './SplitHandle'
import { useDraft } from './useDraft'

type EditorWorkspaceProps = {
  problem: ProblemDetail
  statement: ReactNode
}

const NO_DIAGNOSTICS: Diagnostic[] = []

/**
 * Two resizable columns ≥ 72 rem; stacked statement → editor → results → sticky actions below (editor wireframe).
 * Run / Submit / polling come from the submissions feature; the results drawer sits under the code.
 */
export function EditorWorkspace({ problem, statement }: EditorWorkspaceProps) {
  const { slug, starterCode } = problem
  const draft = useDraft(slug, starterCode)
  const editorRef = useRef<CodeEditorHandle | null>(null)
  const codeRef = useRef(draft.initial)
  const containerRef = useRef<HTMLDivElement | null>(null)
  const statementPercent = useEditorLayoutStore((s) => s.statementPercent)

  const grading = useGrading({
    problemId: problem.id,
    slug,
    // Monaco's value when it is mounted; else the last value it reported (tests mock Monaco).
    getCode: () => editorRef.current?.getValue() ?? codeRef.current,
  })
  useGradingShortcuts(grading.run, grading.submit)

  const save = draft.save
  const onChange = useCallback(
    (code: string) => {
      codeRef.current = code
      save(code)
    },
    [save],
  )

  const reset = useCallback(() => {
    draft.reset()
    codeRef.current = starterCode
    editorRef.current?.setValue(starterCode)
  }, [draft, starterCode])

  const result = grading.result.data
  const compilerOutput = result?.verdict === 'compileError' ? result.compilerOutput : undefined
  const diagnostics = useMemo(
    () => (compilerOutput ? parseDiagnostics(compilerOutput) : NO_DIAGNOSTICS),
    [compilerOutput],
  )

  const jumpTo = useCallback((diagnostic: Diagnostic) => {
    const editor = editorRef.current
    if (!editor || diagnostic.line === undefined) {
      return
    }
    editor.setPosition({ lineNumber: diagnostic.line, column: diagnostic.column ?? 1 })
    editor.revealLineInCenter(diagnostic.line)
    editor.focus()
  }, [])

  const testCount = { run: problem.visibleTests.length, submit: problem.visibleTests.length + problem.hiddenTestCount }

  return (
    <div
      ref={containerRef}
      className="flex flex-1 flex-col editor:h-[calc(100dvh-3rem)] editor:flex-row editor:overflow-hidden"
    >
      {/* FE-11 exception: the column width is a computed, user-chosen value. */}
      <aside
        aria-label="Problem"
        className="min-w-0 border-b editor:min-w-[22rem] editor:overflow-y-auto editor:border-b-0"
        style={{ flexBasis: `${String(statementPercent)}%` }}
      >
        {statement}
      </aside>

      <SplitHandle containerRef={containerRef} />

      <section aria-label="Solution" className="flex min-h-[28rem] min-w-0 flex-1 flex-col">
        <div className="flex h-11 items-center justify-between gap-2 border-b px-3">
          <span className="inline-flex items-center gap-1.5 font-mono text-sm text-ink">
            <FileCode2 aria-hidden="true" className="size-4 text-ink-muted" />
            Solution.cs
          </span>
          <div className="flex items-center gap-2">
            <ResetDialog
              onConfirm={reset}
              onClosed={() => {
                editorRef.current?.focus()
              }}
            />
            <div className="hidden editor:block">
              <RunSubmitButtons grading={grading} showShortcuts />
            </div>
          </div>
        </div>
        <div className="h-[60dvh] min-h-0 flex-1 editor:h-auto">
          <CodeEditor
            slug={slug}
            initialCode={draft.initial}
            onChange={onChange}
            onReady={(editor) => {
              editorRef.current = editor
            }}
            onRun={grading.run}
            onSubmit={grading.submit}
            diagnostics={diagnostics}
          />
        </div>
        <ResultsPanel
          grading={grading}
          testCount={testCount}
          timeoutSeconds={problem.limits.timeoutSeconds}
          onJumpTo={jumpTo}
        />
        <div className="sticky bottom-0 flex justify-end border-t bg-surface p-3 editor:hidden">
          <RunSubmitButtons grading={grading} />
        </div>
      </section>
    </div>
  )
}
