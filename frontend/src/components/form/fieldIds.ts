import { useId } from 'react'

/** Element ids for one form field: the control, its label, its hint and its error message. */
export type FieldIds = {
  control: string
  label: string
  hint: string
  error: string
}

/** Stable ids for a field. Pass `id` to choose the control's id yourself (e.g. to focus it from an error summary). */
export function useFieldIds(id?: string): FieldIds {
  const generated = useId()
  const control = id ?? `field-${generated}`
  return { control, label: `${control}-label`, hint: `${control}-hint`, error: `${control}-error` }
}

/**
 * The value for aria-describedby: the error first, so a screen reader announces it as soon as the control is
 * focused, then the hint. Undefined when there is neither.
 */
export function describedBy(ids: FieldIds, hint: unknown, error: unknown, ...extra: (string | undefined)[]): string | undefined {
  const parts = [error ? ids.error : undefined, hint ? ids.hint : undefined, ...extra].filter(Boolean)
  return parts.length > 0 ? parts.join(' ') : undefined
}
