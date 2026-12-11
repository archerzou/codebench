import { useEffect, useRef, useState } from 'react'
import Editor, { type OnMount } from '@monaco-editor/react'
import { Spinner } from '@/components/Spinner'
import type { Diagnostic } from '@/features/submissions'
import { useResolvedTheme } from '@/stores/useThemeStore'
import { defineCodebenchTheme, monaco } from './monaco'

export type CodeEditorHandle = Parameters<OnMount>[0]

type CodeEditorProps = {
  slug: string
  initialCode: string
  onChange: (code: string) => void
  onReady?: (editor: CodeEditorHandle) => void
  /** Ctrl/Cmd+Enter and Ctrl/Cmd+Shift+Enter inside the editor (Monaco would otherwise take them). */
  onRun?: () => void
  onSubmit?: () => void
  /** Compiler errors of the last result, shown as squiggles; empty clears them. */
  diagnostics?: Diagnostic[]
}

const MONO_FALLBACK = '"JetBrains Mono", ui-monospace, "Cascadia Code", "SF Mono", Consolas, monospace'
const MARKER_OWNER = 'codebench'
const NO_DIAGNOSTICS: Diagnostic[] = []

function monoFont(): string {
  const value = getComputedStyle(document.documentElement).getPropertyValue('--font-mono').trim()
  return value === '' ? MONO_FALLBACK : value
}

/** Monaco (`csharp`) with the CodeBench theme. One model per problem (`{slug}/Solution.cs`). */
export function CodeEditor({
  slug,
  initialCode,
  onChange,
  onReady,
  onRun,
  onSubmit,
  diagnostics = NO_DIAGNOSTICS,
}: CodeEditorProps) {
  const theme = useResolvedTheme()
  // State, not a ref: a result can arrive before Monaco mounts (e.g. a Submit replayed after sign-in), and mounting
  // must then re-run the marker effect below.
  const [editor, setEditor] = useState<CodeEditorHandle | null>(null)
  const commands = useRef({ onRun, onSubmit })
  useEffect(() => {
    commands.current = { onRun, onSubmit }
  })

  // Re-read the tokens when the theme flips: <html class="dark"> has already changed by now.
  useEffect(() => {
    monaco.editor.setTheme(defineCodebenchTheme(monaco, theme === 'dark'))
  }, [theme])

  // Compile errors → markers (results wireframe): line/column from the runner, 1-based like Monaco.
  useEffect(() => {
    const model = editor?.getModel()
    if (!model) {
      return
    }
    monaco.editor.setModelMarkers(
      model,
      MARKER_OWNER,
      diagnostics
        .filter((d) => d.line !== undefined)
        .map((d) => {
          const line = Math.min(d.line ?? 1, model.getLineCount())
          const column = d.column ?? 1
          const word = model.getWordAtPosition({ lineNumber: line, column })
          return {
            severity: monaco.MarkerSeverity.Error,
            message: d.code ? `${d.code}: ${d.message}` : d.message,
            startLineNumber: line,
            startColumn: column,
            endLineNumber: line,
            endColumn: word ? word.endColumn : model.getLineMaxColumn(line),
          }
        }),
    )
  }, [diagnostics, editor])

  return (
    <Editor
      path={`${slug}/Solution.cs`}
      defaultLanguage="csharp"
      defaultValue={initialCode}
      theme={theme === 'dark' ? 'codebench-dark' : 'codebench-light'}
      loading={<Spinner label="Loading editor" />}
      beforeMount={() => {
        defineCodebenchTheme(monaco, theme === 'dark')
      }}
      onMount={(mounted) => {
        mounted.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Enter, () => {
          commands.current.onRun?.()
        })
        mounted.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyMod.Shift | monaco.KeyCode.Enter, () => {
          commands.current.onSubmit?.()
        })
        setEditor(mounted)
        onReady?.(mounted)
      }}
      onChange={(value) => {
        onChange(value ?? '')
      }}
      options={{
        fontFamily: monoFont(),
        fontSize: 14,
        lineHeight: 22,
        minimap: { enabled: false },
        scrollBeyondLastLine: false,
        tabSize: 4,
        automaticLayout: true,
        renderLineHighlight: 'line',
        padding: { top: 12 },
        ariaLabel: 'Solution code editor',
        accessibilitySupport: 'auto',
      }}
    />
  )
}
