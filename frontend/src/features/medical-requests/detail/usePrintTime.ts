import { useEffect, useState } from 'react'
import { flushSync } from 'react-dom'

/**
 * When the page was printed, for the printed copy's note: updated just before the browser lays out the page for
 * printing (flushSync, so the new time is rendered before the print snapshot).
 */
export function usePrintTime(): string {
  const [printedAt, setPrintedAt] = useState(() => new Date().toISOString())
  useEffect(() => {
    const update = () => flushSync(() => setPrintedAt(new Date().toISOString()))
    window.addEventListener('beforeprint', update)
    return () => window.removeEventListener('beforeprint', update)
  }, [])
  return printedAt
}
