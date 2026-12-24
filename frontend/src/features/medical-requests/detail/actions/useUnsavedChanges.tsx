import { useEffect, useState, type ReactNode } from 'react'
import { Dialog } from '../../../../components/Dialog.tsx'
import { setLeaveGuard } from '../../../../routes/leaveGuard.ts'
import { at } from './actionText.ts'

/**
 * Asks before a page with unsaved changes is left: a dialog for links, the menu, Back and Forward, and the browser's
 * own question for closing or reloading the tab. Returns the dialog to render while it is asking.
 */
export function useUnsavedChanges(dirty: boolean): ReactNode {
  const [asking, setAsking] = useState<{ leave: () => void } | null>(null)

  useEffect(() => {
    if (!dirty) {
      return
    }
    const release = setLeaveGuard((leave) => setAsking({ leave }))
    const warn = (event: BeforeUnloadEvent) => event.preventDefault()
    window.addEventListener('beforeunload', warn)
    return () => {
      release()
      window.removeEventListener('beforeunload', warn)
    }
  }, [dirty])

  if (!asking) {
    return null
  }
  return (
    <Dialog
      title={at('unsaved.title')}
      onClose={() => setAsking(null)}
      actions={
        <>
          <button type="button" className="button button--primary" onClick={() => setAsking(null)}>
            {at('unsaved.stay')}
          </button>
          <button
            type="button"
            className="button button--danger"
            onClick={() => {
              setAsking(null)
              asking.leave()
            }}
          >
            {at('unsaved.leave')}
          </button>
        </>
      }
    >
      <p>{at('unsaved.text')}</p>
    </Dialog>
  )
}
