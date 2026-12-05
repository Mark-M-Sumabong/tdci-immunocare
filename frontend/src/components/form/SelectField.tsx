import type { ReactNode } from 'react'
import { describedBy, useFieldIds } from './fieldIds.ts'
import { FieldLabel, FieldMessages } from './FieldMessages.tsx'
import './form.css'

export type SelectOption = {
  value: string
  label: string
}

type SelectFieldProps = {
  label: string
  options: readonly SelectOption[]
  /** The chosen value, or '' for none. */
  value: string
  onChange: (value: string) => void
  /** The first, empty choice (e.g. "Choose a purpose"); omit when a choice is always made. */
  placeholder?: string
  id?: string
  name?: string
  required?: boolean
  requiredText?: string
  hint?: ReactNode
  error?: string
  disabled?: boolean
  onBlur?: () => void
}

/** A native drop-down with label, hint and error, wired for screen readers like the other fields. */
export function SelectField({
  label,
  options,
  value,
  onChange,
  placeholder,
  id,
  name,
  required,
  requiredText,
  hint,
  error,
  disabled,
  onBlur,
}: SelectFieldProps) {
  const ids = useFieldIds(id)
  return (
    <div className="field">
      <FieldLabel ids={ids} required={required} requiredText={requiredText}>
        {label}
      </FieldLabel>
      <select
        id={ids.control}
        name={name}
        className="field__control"
        value={value}
        disabled={disabled}
        aria-required={required || undefined}
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy(ids, hint, error)}
        onChange={(event) => onChange(event.target.value)}
        onBlur={onBlur}
      >
        {placeholder !== undefined ? <option value="">{placeholder}</option> : null}
        {options.map((option) => (
          <option key={option.value} value={option.value}>
            {option.label}
          </option>
        ))}
      </select>
      <FieldMessages ids={ids} hint={hint} error={error} />
    </div>
  )
}
