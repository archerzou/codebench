import { describe, expect, it } from 'vitest'
import { parseDiagnostics } from './diagnostics'

describe('parseDiagnostics', () => {
  it('reads line, column, code and message from the runner output', () => {
    const output = [
      "(3,9): error CS0165: Use of unassigned local variable 's'",
      "(12,1): error CS1002: ; expected",
    ].join('\n')

    expect(parseDiagnostics(output)).toEqual([
      { line: 3, column: 9, code: 'CS0165', message: "Use of unassigned local variable 's'" },
      { line: 12, column: 1, code: 'CS1002', message: '; expected' },
    ])
  })

  it('keeps errors without a position and other lines as plain messages', () => {
    const output = "error CS7036: There is no argument given\r\n… and 3 more errors\r\n"

    expect(parseDiagnostics(output)).toEqual([
      { code: 'CS7036', message: 'There is no argument given' },
      { message: '… and 3 more errors' },
    ])
  })

  it('returns nothing for no output', () => {
    expect(parseDiagnostics(null)).toEqual([])
    expect(parseDiagnostics('')).toEqual([])
  })
})
