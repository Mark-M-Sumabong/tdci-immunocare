import { useState } from 'react'
import { FormDialog } from '../../../../../components/FormDialog.tsx'
import { SelectField } from '../../../../../components/form/SelectField.tsx'
import type { TrackingCommandService } from '../../services/commands.ts'
import { ft, reminderLabel } from '../flowText.ts'
import { NoteField } from './NoteField.tsx'
import type { ActionDone } from './relatedActions.ts'
import { useTrackingCommand } from './useTrackingCommand.ts'

type SendCrewReminderFormProps = {
  id: number
  crewName: string
  /** The reminders that fit the request now. */
  templates: readonly string[]
  service: TrackingCommandService
  onClose: () => void
  onDone: (done: ActionDone) => void
  onChanged: () => void
}

/** Send Reminder to Crew (decision 8): a fixed text and an optional note, once in 24 hours. It is queued, not delivered yet. */
export function SendCrewReminderForm({ id, crewName, templates, service, onClose, onDone, onChanged }: SendCrewReminderFormProps) {
  const [chosen, setChosen] = useState<string | null>(null)
  const [note, setNote] = useState('')
  const { busy, error, fieldErrors, run } = useTrackingCommand(['template', 'note'], onChanged)
  // The first one that fits, until another is chosen; a reload may take the chosen one away.
  const template = chosen !== null && templates.includes(chosen) ? chosen : (templates[0] ?? '')

  const submit = async () => {
    const input = { template, note: note.trim() || null }
    const change = await run(input, (key) => service.remindCrew(id, input, key))
    if (change) {
      onDone({ kind: 'reminded', nextAt: change.nextReminderAt, looksClinical: change.looksClinical })
    }
  }

  return (
    <FormDialog
      title={ft('view.shortcuts.remind-crew')}
      description={<p>{ft('actions.reminder.text', { name: crewName })}</p>}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={ft('actions.reminder.submit')}
      busyLabel={ft('actions.reminder.busy')}
      cancelLabel={ft('actions.close')}
      busy={busy}
      error={error}
      submitDisabled={template === ''}
    >
      <SelectField
        label={ft('actions.reminder.template')}
        options={templates.map((code) => ({ value: code, label: reminderLabel(code) }))}
        value={template}
        onChange={setChosen}
        error={fieldErrors.template}
        disabled={busy}
      />
      <NoteField value={note} onChange={setNote} error={fieldErrors.note} disabled={busy} />
    </FormDialog>
  )
}
