import { SelectableCardGroup } from '../../../components/form/SelectableCardGroup.tsx'
import type { Person } from './types.ts'

type PeoplePickerProps = {
  name: string
  label: string
  people: readonly Person[]
  /** Shown when there is nobody to choose. */
  empty: string
  chosen: string[]
  error?: string
  disabled?: boolean
  onChange: (chosen: string[]) => void
}

/** Colleagues to choose from, several at a time. */
export function PeoplePicker({ name, label, people, empty, chosen, error, disabled, onChange }: PeoplePickerProps) {
  return people.length === 0 ? (
    <p>{empty}</p>
  ) : (
    <SelectableCardGroup
      multiple
      name={name}
      label={label}
      columns={1}
      className="compliance__people"
      value={chosen}
      error={error}
      disabled={disabled}
      onChange={onChange}
      options={people.map((person) => ({ value: String(person.id), label: person.name }))}
    />
  )
}
