import { FieldLabel, FieldMessages } from '../../components/form/FieldMessages.tsx'
import { describedBy, useFieldIds } from '../../components/form/fieldIds.ts'
import type { NamedReference } from './addClinic.ts'
import { ct } from './clinicText.ts'

type ServicesFieldProps = { label?: string; serviceTypes: readonly NamedReference[]; chosen: readonly number[]; onChange: (ids: number[]) => void; error?: string; disabled?: boolean }

/** What a clinic offers, or a price covers, as checkboxes. */
export function ServicesField({ label = ct('add.services'), serviceTypes, chosen, onChange, error, disabled }: ServicesFieldProps) {
  const ids = useFieldIds(undefined)
  return (
    <div className="field" role="group" aria-labelledby={ids.label} aria-describedby={describedBy(ids, undefined, error)}>
      <FieldLabel ids={ids} asText>
        {label}
      </FieldLabel>
      <div className="clinics__services">
        {serviceTypes.map(({ id, name }) => (
          <label key={id}>
            <input
              type="checkbox"
              checked={chosen.includes(id)}
              disabled={disabled}
              onChange={(event) => onChange(event.target.checked ? [...chosen, id] : chosen.filter((other) => other !== id))}
            />
            {name}
          </label>
        ))}
      </div>
      <FieldMessages ids={ids} error={error} />
    </div>
  )
}
