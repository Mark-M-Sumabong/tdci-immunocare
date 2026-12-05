import type { ReactNode } from 'react'
import { describedBy, useFieldIds } from './fieldIds.ts'
import { FieldLabel, FieldMessages } from './FieldMessages.tsx'
import './form.css'

type TextareaWithCounterProps = {
  label: string
  value: string
  onChange: (value: string) => void
  /** Most characters allowed. The browser stops typing there; the counter shows how many are used. */
  maxLength: number
  id?: string
  name?: string
  placeholder?: string
  rows?: number
  required?: boolean
  requiredText?: string
  hint?: ReactNode
  error?: string
  disabled?: boolean
  onBlur?: () => void
  /** The visible counter, e.g. (used, max) => `${used} / ${max}` (the default). */
  formatCount?: (used: number, max: number) => string
  /** What a screen reader hears near the limit, e.g. (left) => `${left} characters left` (the default). */
  formatRemaining?: (left: number) => string
}

/** Characters left at which screen readers start hearing the count. */
const ANNOUNCE_FROM = 20

/**
 * A multi-line text field with a character counter (e.g. Remarks, at most 500 characters). Lengths are counted the
 * way the API counts them (UTF-16 code units), so the counter and the server agree. The counter is part of the
 * field's description; only the last few characters are announced as they are typed, to avoid noise.
 */
export function TextareaWithCounter({
  label,
  value,
  onChange,
  maxLength,
  id,
  name,
  placeholder,
  rows = 4,
  required,
  requiredText,
  hint,
  error,
  disabled,
  onBlur,
  formatCount = (used, max) => `${used} / ${max}`,
  formatRemaining = (left) => `${left} ${left === 1 ? 'character' : 'characters'} left`,
}: TextareaWithCounterProps) {
  const ids = useFieldIds(id)
  const counterId = `${ids.control}-counter`
  const used = value.length
  const left = Math.max(maxLength - used, 0)

  return (
    <div className="field">
      <FieldLabel ids={ids} required={required} requiredText={requiredText}>
        {label}
      </FieldLabel>
      <textarea
        id={ids.control}
        name={name}
        className="field__control"
        value={value}
        rows={rows}
        maxLength={maxLength}
        placeholder={placeholder}
        required={required}
        disabled={disabled}
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy(ids, hint, error, counterId)}
        onChange={(event) => onChange(event.target.value)}
        onBlur={onBlur}
      />
      <div className="field__footer">
        <div>
          <FieldMessages ids={ids} hint={hint} error={error} />
        </div>
        <span id={counterId} className={`field__counter${used > maxLength ? ' field__counter--over' : ''}`}>
          {formatCount(used, maxLength)}
        </span>
      </div>
      <span className="visually-hidden" aria-live="polite">
        {left <= ANNOUNCE_FROM ? formatRemaining(left) : ''}
      </span>
    </div>
  )
}
