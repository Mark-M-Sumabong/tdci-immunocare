import type { ReactNode } from 'react'

/** One step of a wizard, as the stepper shows it. */
export type WizardStep = {
  id: string
  label: string
  /** A short line under the label on wide screens. */
  description?: string
}

/** Where a step stands, for the stepper's styling and its screen-reader text. */
export type WizardStepState = 'complete' | 'current' | 'upcoming'

/** A wizard footer button. */
export type WizardAction = {
  label: string
  onClick: () => void
  disabled?: boolean
  /** Shows a spinner and `busyLabel`, and disables the button, while the action runs. */
  busy?: boolean
  busyLabel?: string
  icon?: ReactNode
}
