import type { HTMLInputTypeAttribute, ReactNode } from 'react'
import { describedBy, useFieldIds } from './fieldIds.ts'
import { FieldLabel, FieldMessages } from './FieldMessages.tsx'
import './form.css'

type TextFieldProps = {
  label: string
  value: string
  onChange: (value: string) => void
  /** 'text' (default), 'date', … For 'date' the value is "yyyy-MM-dd" or ''; for 'datetime-local' "yyyy-MM-ddTHH:mm". */
  type?: Extract<HTMLInputTypeAttribute, 'text' | 'date' | 'datetime-local' | 'email' | 'tel' | 'search'>
  id?: string
  name?: string
  placeholder?: string
  maxLength?: number
  /** For dates: the earliest allowed ("yyyy-MM-dd", or "yyyy-MM-ddTHH:mm" for datetime-local). */
  min?: string
  /** For dates: the latest allowed, in the same form as `min`. */
  max?: string
  required?: boolean
  requiredText?: string
  hint?: ReactNode
  error?: string
  disabled?: boolean
  autoComplete?: string
  onBlur?: () => void
}

/** A one-line input (text, date, …) with label, hint and error, wired for screen readers like the other fields. */
export function TextField({
  label,
  value,
  onChange,
  type = 'text',
  id,
  name,
  placeholder,
  maxLength,
  min,
  max,
  required,
  requiredText,
  hint,
  error,
  disabled,
  autoComplete,
  onBlur,
}: TextFieldProps) {
  const ids = useFieldIds(id)
  return (
    <div className="field">
      <FieldLabel ids={ids} required={required} requiredText={requiredText}>
        {label}
      </FieldLabel>
      <input
        id={ids.control}
        name={name}
        type={type}
        className="field__control"
        value={value}
        placeholder={placeholder}
        maxLength={maxLength}
        min={min}
        max={max}
        disabled={disabled}
        autoComplete={autoComplete}
        aria-required={required || undefined}
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy(ids, hint, error)}
        onChange={(event) => onChange(event.target.value)}
        onBlur={onBlur}
      />
      <FieldMessages ids={ids} hint={hint} error={error} />
    </div>
  )
}
