import { useId } from 'react'
import { SelectField } from '../../../../../../components/form/SelectField.tsx'
import { TextField } from '../../../../../../components/form/TextField.tsx'
import { ct, personDetail, personName, word } from '../communicationText.ts'
import { contactKey } from '../conversation.ts'
import { RECORDED_SOURCES, type Person, type RecordedSource } from '../types.ts'

/** What the toggle collects: who it came from, how, and when it was received (local `datetime-local` value). */
export type RecordDraft = {
  on: boolean
  contactKey: string
  source: RecordedSource
  receivedAt: string
}

type RecordExternalToggleProps = {
  draft: RecordDraft
  onChange: (draft: RecordDraft) => void
  contacts: readonly Person[]
  disabled?: boolean
  receivedAtError?: string
}

/**
 * "Record a message received" (RecordExternalMessage, B1): for a reply that came by email, phone or in person, posted as
 * the clinic contact's or crew member's, recorded by the user. Off by default; the fields appear when it is switched on.
 */
export function RecordExternalToggle({ draft, onChange, contacts, disabled = false, receivedAtError }: RecordExternalToggleProps) {
  const hintId = useId()
  return (
    <fieldset className="comm-record">
      <legend className="visually-hidden">{ct('record.toggle')}</legend>
      <label className="comm-record__toggle">
        <input
          type="checkbox"
          checked={draft.on}
          disabled={disabled}
          aria-describedby={hintId}
          onChange={(event) => onChange({ ...draft, on: event.target.checked })}
        />
        {ct('record.toggle')}
      </label>
      <p id={hintId} className="comm-hint">
        {ct('record.toggleHint')}
      </p>
      {draft.on ? (
        contacts.length === 0 ? (
          <p className="comm-hint">{ct('record.noContacts')}</p>
        ) : (
          <div className="comm-record__fields">
            <SelectField
              label={ct('record.from')}
              value={draft.contactKey}
              onChange={(value) => onChange({ ...draft, contactKey: value })}
              placeholder={ct('record.chooseContact')}
              options={contacts.map((person) => ({
                value: contactKey(person),
                label: [personName(person), personDetail(person)].filter(Boolean).join(' · '),
              }))}
              disabled={disabled}
            />
            <SelectField
              label={ct('record.source')}
              value={draft.source}
              onChange={(value) => onChange({ ...draft, source: value as RecordedSource })}
              options={RECORDED_SOURCES.map((source) => ({ value: source, label: word('sources', source) }))}
              disabled={disabled}
            />
            <TextField
              label={ct('record.receivedAt')}
              type="datetime-local"
              value={draft.receivedAt}
              onChange={(value) => onChange({ ...draft, receivedAt: value })}
              error={receivedAtError}
              disabled={disabled}
            />
          </div>
        )
      ) : null}
    </fieldset>
  )
}
