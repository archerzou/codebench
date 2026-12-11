/** One compiler error from the runner's `compilerOutput` (`(line,col): error CS0165: message`). */
export type Diagnostic = {
  /** 1-based; absent when the error has no position in the learner's code (e.g. "no method SumOfEvens"). */
  line?: number
  column?: number
  code?: string
  message: string
  /** Set on the runner's overflow line (`… and 35 more errors`): how many errors it didn't list. */
  omitted?: number
}

const positioned = /^\((\d+),(\d+)\):\s*error\s+([A-Z]+\d+):\s*(.*)$/
const unpositioned = /^error\s+([A-Z]+\d+):\s*(.*)$/
const overflow = /^(?:…|\.\.\.)\s*and\s+(\d+)\s+more\s+errors?$/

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
      const more = overflow.exec(line)
      if (more) {
        return { message: line, omitted: Number(more[1]) }
      }
      return { message: line }
    })
}

/**
 * How many compiler errors there are: listed ones plus those the runner left out (it lists at most 25, then
 * `… and N more errors`). The overflow line itself is not an error. Output without error codes counts its lines.
 */
export function countErrors(diagnostics: Diagnostic[]): number {
  const listed = diagnostics.filter((d) => d.omitted === undefined)
  const withCode = listed.filter((d) => d.code !== undefined).length
  const omitted = diagnostics.reduce((sum, d) => sum + (d.omitted ?? 0), 0)
  return (withCode > 0 ? withCode : listed.length) + omitted
}
