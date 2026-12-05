import type { ReactNode } from 'react'
import { CircleAlert } from 'lucide-react'
import type { FieldIds } from './fieldIds.ts'
import './form.css'

type FieldLabelProps = {
  ids: FieldIds
  children: ReactNode
  required?: boolean
  /** Screen-reader text for the required marker (default "required"). */
  requiredText?: string
  /** Render as <span> with the label id (for groups and comboboxes labelled with aria-labelledby). */
  asText?: boolean
}

/** The field's label, with a red asterisk when the field is required. */
export function FieldLabel({ ids, children, required, requiredText = 'required', asText }: FieldLabelProps) {
  const marker = required ? (
    <>
      <span className="field__required" aria-hidden="true">
        {' '}
        *
      </span>
      <span className="visually-hidden"> ({requiredText})</span>
    </>
  ) : null

  return asText ? (
    <span id={ids.label} className="field__label">
      {children}
      {marker}
    </span>
  ) : (
    <label id={ids.label} htmlFor={ids.control} className="field__label">
      {children}
      {marker}
    </label>
  )
}

type FieldMessagesProps = {
  ids: FieldIds
  hint?: ReactNode
  error?: string
}

/** The hint and the error under a field. Their ids are what the control's aria-describedby points to. */
export function FieldMessages({ ids, hint, error }: FieldMessagesProps) {
  return (
    <>
      {hint ? (
        <p id={ids.hint} className="field__hint">
          {hint}
        </p>
      ) : null}
      {error ? (
        <p id={ids.error} className="field__error">
          <CircleAlert size={14} aria-hidden="true" />
          {error}
        </p>
      ) : null}
    </>
  )
}
