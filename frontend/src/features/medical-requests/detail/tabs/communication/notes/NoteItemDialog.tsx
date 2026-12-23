import { useState } from 'react'
import { FormDialog } from '../../../../../../components/FormDialog.tsx'
import { AsyncSearchSelect } from '../../../../../../components/form/AsyncSearchSelect.tsx'
import { SelectField } from '../../../../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../../../../components/form/TextareaWithCounter.tsx'
import { TextField } from '../../../../../../components/form/TextField.tsx'
import { documentSource } from '../../../../../../components/communication/richText.ts'
import { ct, personName, word } from '../communicationText.ts'
import type { CommunicationServices } from '../services/index.ts'
import { newIdempotencyKey } from '../services/shared.ts'
import { NOTE_KINDS, NOTE_MAX_LENGTH, type Message, type NoteItem, type NoteItemInput, type NoteKind, type UpdateNoteItemInput } from '../types.ts'

type Assignee = { userId: number; name: string }

/** What the dialog opens on: a new item (perhaps from a message), or an item to edit. */
export type NoteDialogTarget = { mode: 'create'; kind: NoteKind; source: Message | null } | { mode: 'edit'; item: NoteItem }

type NoteItemDialogProps = {
  requestId: number
  services: CommunicationServices
  target: NoteDialogTarget
  /** The viewer: offered first as the assignee ("Me"), since the people search leaves them out (it serves mentions). */
  me: { userId: number; name: string }
  onCreate: (input: NoteItemInput, key: string) => Promise<string | null>
  onUpdate: (itemId: number, input: UpdateNoteItemInput) => Promise<string | null>
  onClose: () => void
}

/**
 * Add or edit a key note, action or decision (B5). From a message, the text starts as the message's text and the item
 * links back to it. An action takes an assignee (searched among the people who may read the request's Internal Team
 * conversation) and a due date.
 */
export function NoteItemDialog({ requestId, services, target, me, onCreate, onUpdate, onClose }: NoteItemDialogProps) {
  const editing = target.mode === 'edit' ? target.item : null
  const source = target.mode === 'create' ? target.source : null
  const [kind, setKind] = useState<NoteKind>(editing ? (editing.kind as NoteKind) : target.mode === 'create' ? target.kind : 'KeyNote')
  const [text, setText] = useState(() =>
    editing ? documentSource(editing.text) : source?.body ? documentSource(source.body).slice(0, NOTE_MAX_LENGTH) : '',
  )
  const [assignee, setAssignee] = useState<Assignee | null>(
    editing?.assignee?.userId != null ? { userId: editing.assignee.userId, name: personName(editing.assignee) } : null,
  )
  const [dueDate, setDueDate] = useState(editing?.dueDate ?? '')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [touched, setTouched] = useState(false)
  const [key] = useState(newIdempotencyKey)

  const isAction = kind === 'Action'

  const submit = async () => {
    setTouched(true)
    if (!text.trim()) {
      return
    }
    setBusy(true)
    setError(null)
    const problem = editing
      ? await onUpdate(editing.id, {
          version: editing.version,
          text: text.trim(),
          assigneeUserId: isAction ? (assignee?.userId ?? null) : null,
          dueDate: isAction && dueDate ? dueDate : null,
        })
      : await onCreate(
          {
            kind,
            text: text.trim(),
            sourceMessageId: source?.id ?? null,
            assigneeUserId: isAction ? (assignee?.userId ?? null) : null,
            dueDate: isAction && dueDate ? dueDate : null,
          },
          key,
        )
    setBusy(false)
    if (problem) {
      setError(problem)
    } else {
      onClose()
    }
  }

  return (
    <FormDialog
      title={editing ? word('notes.dialog.editTitle', kind) : word('notes.dialog.createTitle', kind)}
      description={source ? ct('notes.dialog.source', { author: personName(source.author) }) : undefined}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={ct('notes.dialog.save')}
      cancelLabel={ct('notes.dialog.cancel')}
      busy={busy}
      busyLabel={ct('notes.dialog.saving')}
      error={error}
    >
      {editing ? null : (
        <SelectField
          label={ct('notes.dialog.kind')}
          value={kind}
          onChange={(value) => setKind(value as NoteKind)}
          options={NOTE_KINDS.map((value) => ({ value, label: word('notes.kinds', value) }))}
        />
      )}
      <TextareaWithCounter
        label={ct('notes.dialog.text')}
        value={text}
        onChange={setText}
        maxLength={NOTE_MAX_LENGTH}
        rows={4}
        required
        error={touched && !text.trim() ? ct('notes.dialog.textRequired') : undefined}
      />
      {isAction ? (
        <div className="comm-form-row">
          <AsyncSearchSelect<Assignee>
            label={ct('notes.dialog.assignee')}
            placeholder={ct('notes.dialog.searchAssignee')}
            value={assignee}
            onChange={setAssignee}
            search={async (query, _page, signal) => {
              const people = await services.people.mentionable(requestId, query, { sensitivity: 'Standard' }, signal)
              const others = people.flatMap((person) => (person.userId != null ? [{ userId: person.userId, name: personName(person) }] : []))
              const self = { userId: me.userId, name: ct('notes.dialog.me', { name: me.name }) }
              const term = query.trim().toLowerCase()
              return { items: !term || me.name.toLowerCase().includes(term) ? [self, ...others] : others, hasMore: false }
            }}
            getKey={(person) => person.userId}
            getLabel={(person) => person.name}
          />
          <TextField label={ct('notes.dialog.dueDate')} type="date" value={dueDate} onChange={setDueDate} />
        </div>
      ) : null}
    </FormDialog>
  )
}
