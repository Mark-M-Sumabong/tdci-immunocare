import { useEffect } from 'react'

/** Runs `load` once when shown: the document types are fetched when the files are first opened. */
export function LoadOnMount({ load }: { load: () => void }) {
  useEffect(() => {
    load()
  }, [load])
  return null
}
