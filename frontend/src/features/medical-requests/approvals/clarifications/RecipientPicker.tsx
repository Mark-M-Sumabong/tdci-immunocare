import { X } from 'lucide-react'
import { useId } from 'react'
import { AsyncSearchSelect } from '../../../../components/form/AsyncSearchSelect.tsx'
import type { ClarificationRecipient } from '../types.ts'
import { inGroup, toggle } from './clarificationForm.ts'
import { clt } from './clarificationText.ts'

type RecipientPickerProps = {
  people: readonly ClarificationRecipient[]
  chosen: readonly number[]
  onChange: (chosen: readonly number[]) => void
  error?: string
  disabled: boolean
}

/** Send To: the requester, the people with the two roles, and anyone else who can open the request, found by name. */
export function RecipientPicker({ people, chosen, onChange, error, disabled }: RecipientPickerProps) {
  const errorId = useId()
  const others = inGroup(people, 'Other')
  const chosenOthers = others.filter((person) => chosen.includes(person.userId))
  const readsOnly = (person: ClarificationRecipient) => (person.canRespond ? null : <span className="comm-muted"> · {clt('send.readsOnly')}</span>)
  const box = (person: ClarificationRecipient, label: string) => (
    <label key={person.userId} className="comm-check">
      <input type="checkbox" checked={chosen.includes(person.userId)} disabled={disabled} onChange={(event) => onChange(toggle(chosen, person.userId, event.target.checked))} />
      <span>
        {label}
        {readsOnly(person)}
      </span>
    </label>
  )
  return (
    <fieldset className="comm-fieldset clarification-recipients" aria-describedby={error ? errorId : undefined}>
      <legend>
        {clt('send.sendTo')}
        <span className="field__required" aria-hidden="true">
          {' '}
          *
        </span>
        <span className="visually-hidden"> ({clt('send.required')})</span>
      </legend>
      {inGroup(people, 'Requester').map((person) => box(person, clt('send.requester', { name: person.name })))}
      {(['DeploymentOfficer', 'ClinicCoordinator'] as const).map((group) => {
        const members = inGroup(people, group)
        return (
          <fieldset key={group} className="comm-fieldset clarification-recipients__group">
            <legend>{clt(`send.groups.${group}`)}</legend>
            {members.length === 0 ? <p className="hub__muted hub__note">{clt('send.noOne')}</p> : members.map((person) => box(person, person.name))}
          </fieldset>
        )
      })}
      {others.length > 0 ? (
        <>
          <AsyncSearchSelect<ClarificationRecipient>
            label={clt('send.groups.Other')}
            hint={clt('send.othersHint')}
            placeholder={clt('send.searchOthers')}
            value={null}
            onChange={(person) => {
              if (person) onChange(toggle(chosen, person.userId, true))
            }}
            // The people came with the dialog, so nothing is asked of the server.
            search={(text) => {
              const words = text.trim().toLowerCase()
              return Promise.resolve({ items: others.filter((person) => !chosen.includes(person.userId) && person.name.toLowerCase().includes(words)), hasMore: false })
            }}
            getKey={(person) => person.userId}
            getLabel={(person) => person.name}
            renderOption={(person) => (
              <span>
                {person.name}
                {readsOnly(person)}
              </span>
            )}
            disabled={disabled}
          />
          {chosenOthers.length > 0 ? (
            <ul className="comm-people">
              {chosenOthers.map((person) => (
                <li key={person.userId} className="comm-chip">
                  {person.name}
                  {readsOnly(person)}
                  <button
                    type="button"
                    className="comm-icon-button"
                    aria-label={clt('send.remove', { name: person.name })}
                    disabled={disabled}
                    onClick={() => onChange(toggle(chosen, person.userId, false))}
                  >
                    <X size={14} aria-hidden="true" />
                  </button>
                </li>
              ))}
            </ul>
          ) : null}
        </>
      ) : null}
      {error ? (
        <p id={errorId} className="comm-error" role="alert">
          {error}
        </p>
      ) : null}
    </fieldset>
  )
}
