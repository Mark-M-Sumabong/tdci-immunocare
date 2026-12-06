import type { ReactNode } from 'react'

/** One choice of a radio or checkbox group. `value` is what onChange receives; the rest is what the user sees. */
export type RadioOption<T extends string> = {
  value: T
  label: string
  description?: string
  icon?: ReactNode
  disabled?: boolean
}

/** Props every choice group has, whatever it lets the user choose. Every visible text comes from the caller (translated). */
export type ChoiceGroupCommonProps<T extends string> = {
  /** Groups the inputs; also the base of their ids. Must be unique on the page. */
  name: string
  label: string
  options: readonly RadioOption<T>[]
  required?: boolean
  requiredText?: string
  hint?: ReactNode
  error?: string
  disabled?: boolean
  /** Hide the label visually (it is still read to screen readers). */
  hideLabel?: boolean
  className?: string
}

/** Props shared by SelectableCardGroup (single choice) and PillRadioGroup. */
export type RadioGroupProps<T extends string> = ChoiceGroupCommonProps<T> & {
  /** The chosen value, or null when nothing is chosen yet. */
  value: T | null
  onChange: (value: T) => void
}

/** Props of a group where any number of options can be chosen (SelectableCardGroup with `multiple`). */
export type CheckboxGroupProps<T extends string> = ChoiceGroupCommonProps<T> & {
  /** The chosen values; empty when nothing is chosen. */
  value: readonly T[]
  /** The new selection, in the order of `options`. */
  onChange: (value: T[]) => void
}
