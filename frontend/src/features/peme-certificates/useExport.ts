import { useCallback, useState } from 'react'
import { saveBlob } from '../../utils/saveBlob.ts'
import { describeProblem } from '../medical-requests/services/http.ts'
import type { ExportedFile } from '../workforce-readiness/services/index.ts'
import { pt } from './certificateText.ts'

export type ExportMessage = { kind: 'working' | 'done' | 'failed'; text: string }

/** Downloads a list and says how it went. */
export function useExport() {
  const [message, setMessage] = useState<ExportMessage | null>(null)
  const clear = useCallback(() => setMessage(null), [])
  const start = async (load: () => Promise<ExportedFile>) => {
    setMessage({ kind: 'working', text: pt('export.working') })
    try {
      const { blob, fileName } = await load()
      saveBlob(blob, fileName)
      setMessage({ kind: 'done', text: pt('export.done', { name: fileName }) })
    } catch (error) {
      setMessage({ kind: 'failed', text: pt('export.failed', { message: describeProblem(error) }) })
    }
  }
  return { message, start, clear }
}
