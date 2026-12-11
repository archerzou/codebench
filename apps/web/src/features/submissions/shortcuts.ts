import { useEffect, useRef } from 'react'

export const isMac = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.userAgent)

/** Ctrl/Cmd+Enter = Run, Ctrl/Cmd+Shift+Enter = Submit (editor wireframe). */
export function gradingShortcut(event: Pick<KeyboardEvent, 'key' | 'ctrlKey' | 'metaKey' | 'shiftKey' | 'altKey'>) {
  if (event.key !== 'Enter' || event.altKey || !(event.ctrlKey || event.metaKey)) {
    return undefined
  }
  return event.shiftKey ? 'submit' : 'run'
}

/**
 * The shortcuts anywhere on the page outside Monaco. Inside Monaco they are editor commands (registered by
 * `CodeEditor`), because Monaco handles Ctrl+Enter itself and stops the event.
 */
export function useGradingShortcuts(onRun: () => void, onSubmit: () => void) {
  const handlers = useRef({ onRun, onSubmit })
  useEffect(() => {
    handlers.current = { onRun, onSubmit }
  })

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      const action = gradingShortcut(event)
      if (action === undefined || (event.target instanceof Element && event.target.closest('.monaco-editor'))) {
        return
      }
      event.preventDefault()
      if (action === 'run') {
        handlers.current.onRun()
      } else {
        handlers.current.onSubmit()
      }
    }
    document.addEventListener('keydown', onKeyDown)
    return () => {
      document.removeEventListener('keydown', onKeyDown)
    }
  }, [])
}
