import { useState } from 'react'
import { FormDialog } from '../../../../../components/FormDialog.tsx'
import { AsyncSearchSelect } from '../../../../../components/form/AsyncSearchSelect.tsx'
import { formatMoment } from '../../../create/format.ts'
import { dt } from '../../../detail/detailText.ts'
import type { TrackingCommandService } from '../../services/commands.ts'
import type { AssignableUser, RequestTracking } from '../../types.ts'
import { ft } from '../flowText.ts'
import { NoteField } from './NoteField.tsx'
import type { ActionDone } from './relatedActions.ts'
import { useTrackingCommand } from './useTrackingCommand.ts'

type AssignNotifyFormProps = {
  id: number
  assignee: RequestTracking['assignee']
  service: TrackingCommandService
  onClose: () => void
  onDone: (done: ActionDone) => void
  onChanged: () => void
}

/** Assign to Another User (decision 2): one responsible person, told in the app, or nobody. */
export function AssignNotifyForm({ id, assignee, service, onClose, onDone, onChanged }: AssignNotifyFormProps) {
  const [person, setPerson] = useState<AssignableUser | null>(null)
  const [nobody, setNobody] = useState(false)
  const [note, setNote] = useState('')
  const { busy, error, fieldErrors, setFieldErrors, run } = useTrackingCommand(['assigneeUserId', 'note'], onChanged)

  const submit = async () => {
    if (!nobody && (!person || person.id === assignee?.userId)) {
      setFieldErrors({ assigneeUserId: ft(person ? 'actions.assign.same' : 'actions.assign.choose') })
      return
    }
    const input = { assigneeUserId: nobody ? null : (person?.id ?? null), previousAssigneeUserId: assignee?.userId ?? null, note: note.trim() || null }
    const change = await run(input, (key) => service.assign(id, input, key))
    if (change) {
      onDone(person && !nobody ? { kind: 'assigned', name: person.name, looksClinical: change.looksClinical } : { kind: 'unassigned' })
    }
  }

  return (
    <FormDialog
      title={ft('view.shortcuts.assign')}
      description={
        <p>
          {assignee
            ? ft('actions.assign.current', { name: assignee.name ?? ft('view.someone'), time: formatMoment(assignee.assignedAt) })
            : ft('actions.assign.nobodyYet')}
        </p>
      }
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={ft(nobody ? 'actions.assign.remove' : 'actions.assign.submit')}
      busyLabel={ft('actions.assign.busy')}
      cancelLabel={ft('actions.close')}
      busy={busy}
      error={error}
    >
      <AsyncSearchSelect<AssignableUser>
        label={ft('actions.assign.person')}
        placeholder={ft('actions.assign.placeholder')}
        value={person}
        onChange={(next) => {
          setPerson(next)
          setFieldErrors({})
        }}
        // The API answers one page; the hint says to type a name for the others.
        search={async (text, _page, signal) => ({ items: (await service.assignableUsers(id, text, signal)).items, hasMore: false })}
        getKey={(user) => user.id}
        getLabel={(user) => user.name}
        renderOption={(user) => (
          <span className="hub__stack">
            <span className="hub__strong">{user.name}</span>
            <span className="hub__muted">{user.roles.join(', ')}</span>
          </span>
        )}
        required={!nobody}
        requiredText={dt('decision.required')}
        hint={ft('actions.assign.hint')}
        error={fieldErrors.assigneeUserId}
        disabled={busy || nobody}
      />
      {assignee ? (
        <label className="track__mine">
          <input
            type="checkbox"
            checked={nobody}
            disabled={busy}
            onChange={(event) => {
              setNobody(event.target.checked)
              setFieldErrors({})
            }}
          />
          {ft('actions.assign.nobody')}
        </label>
      ) : null}
      <NoteField value={note} onChange={setNote} error={fieldErrors.note} disabled={busy} />
    </FormDialog>
  )
}
