import { useState } from 'react'
import { Trash2 } from 'lucide-react'
import { FormDialog } from '../../../../components/FormDialog.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { formatMoment } from '../../create/format.ts'
import { at } from './actionText.ts'

type DraftCalloutProps = {
  createdAt: string
  busy: boolean
  onDiscard: () => Promise<void>
}

/** The form shows the viewer's saved draft: since when, and Discard draft, which asks first. */
export function DraftCallout({ createdAt, busy, onDiscard }: DraftCalloutProps) {
  const [discarding, setDiscarding] = useState(false)
  return (
    <InfoCallout title={at('edit.draft.title')}>
      <p>{at('edit.draft.text', { time: formatMoment(createdAt) })}</p>
      <button type="button" className="button button--small" onClick={() => setDiscarding(true)} disabled={busy}>
        <Trash2 size={14} aria-hidden="true" />
        {at('edit.draft.discard')}
      </button>
      {discarding ? (
        <FormDialog
          title={at('edit.draft.discardTitle')}
          onSubmit={() => void onDiscard().then(() => setDiscarding(false))}
          onClose={() => setDiscarding(false)}
          submitLabel={at('edit.draft.discard')}
          busyLabel={at('edit.draft.busy')}
          cancelLabel={at('edit.draft.keep')}
          busy={busy}
          tone="danger"
        >
          <p>{at('edit.draft.discardText')}</p>
        </FormDialog>
      ) : null}
    </InfoCallout>
  )
}
