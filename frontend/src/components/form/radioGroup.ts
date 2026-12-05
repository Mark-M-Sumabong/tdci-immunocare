import type { ReactNode } from 'react'

/** One choice of a radio group. `value` is what onChange receives; the rest is what the user sees. */
export type RadioOption<T extends string> = {
  value: T
  label: string
  description?: string
  icon?: ReactNode
  disabled?: boolean
}

/** Props shared by SelectableCardGroup and PillRadioGroup. Every visible text comes from the caller (translated). */
export type RadioGroupProps<T extends string> = {
  /** Groups the radios; also the base of their ids. Must be unique on the page. */
  name: string
  label: string
  options: readonly RadioOption<T>[]
  /** The chosen value, or null when nothing is chosen yet. */
  value: T | null
  onChange: (value: T) => void
  required?: boolean
  requiredText?: string
  hint?: ReactNode
  error?: string
  disabled?: boolean
  /** Hide the label visually (it is still read to screen readers). */
  hideLabel?: boolean
  className?: string
}
