/** One compiler error from the runner's `compilerOutput` (`(line,col): error CS0165: message`). */
export type Diagnostic = {
  /** 1-based; absent when the error has no position in the learner's code (e.g. "no method SumOfEvens"). */
  line?: number
  column?: number
  code?: string
  message: string
}

const positioned = /^\((\d+),(\d+)\):\s*error\s+([A-Z]+\d+):\s*(.*)$/
const unpositioned = /^error\s+([A-Z]+\d+):\s*(.*)$/

/**
 * Splits the runner's compiler output into diagnostics, one per line. Lines in another shape (the runner's
 * "… and 3 more errors", a grader message) are kept as plain messages, so nothing the learner should read is lost.
 */
export function parseDiagnostics(output: string | null | undefined): Diagnostic[] {
  if (!output) {
    return []
  }

  return output
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter((line) => line !== '')
    .map((line): Diagnostic => {
      const withPosition = positioned.exec(line)
      if (withPosition) {
        const [, row = '', col = '', code, message = ''] = withPosition
        return { line: Number(row), column: Number(col), code, message }
      }
      const withoutPosition = unpositioned.exec(line)
      if (withoutPosition) {
        const [, code, message = ''] = withoutPosition
        return { code, message }
      }
      return { message: line }
    })
}
