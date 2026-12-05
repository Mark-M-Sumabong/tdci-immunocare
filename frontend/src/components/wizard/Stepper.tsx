import { Check } from 'lucide-react'
import type { WizardStep, WizardStepState } from './wizardTypes.ts'
import './wizard.css'

type StepperProps = {
  steps: readonly WizardStep[]
  /** Index of the step being shown (0-based). */
  currentIndex: number
  /** Highest step index the user has reached; earlier steps can be revisited (default: currentIndex). */
  reachedIndex?: number
  /** Called with a step index when the user picks a step they have already reached. Omit to make the stepper read-only. */
  onStepSelect?: (index: number) => void
  /** Accessible name of the stepper, e.g. "Request progress". */
  label: string
  /** Screen-reader text for a step's state (default English: "completed", "current step", "not started"). */
  stateText?: (state: WizardStepState) => string
}

const DEFAULT_STATE_TEXT: Record<WizardStepState, string> = {
  complete: 'completed',
  current: 'current step',
  upcoming: 'not started',
}

/**
 * The numbered steps across the top of a wizard. It is a list inside a <nav>; the current step has
 * aria-current="step", and each step's state is spelled out for screen readers. Steps already reached are buttons
 * when onStepSelect is given; later steps can't be jumped to.
 */
export function Stepper({ steps, currentIndex, reachedIndex = currentIndex, onStepSelect, label, stateText }: StepperProps) {
  const describe = stateText ?? ((state: WizardStepState) => DEFAULT_STATE_TEXT[state])

  return (
    <nav className="stepper" aria-label={label}>
      <ol className="stepper__list">
        {steps.map((step, index) => {
          // Steps before the current one, or reached earlier and left with Back, count as complete.
          const state: WizardStepState = index === currentIndex ? 'current' : index <= reachedIndex ? 'complete' : 'upcoming'
          const selectable = onStepSelect !== undefined && index !== currentIndex && index <= reachedIndex
          const content = (
            <>
              <span className="stepper__marker" aria-hidden="true">
                {state === 'complete' ? <Check size={14} strokeWidth={3} /> : index + 1}
              </span>
              <span className="stepper__text">
                <span className="stepper__label">{step.label}</span>
                {step.description ? <span className="stepper__description">{step.description}</span> : null}
                <span className="visually-hidden">, {describe(state)}</span>
              </span>
            </>
          )

          return (
            <li
              key={step.id}
              className={`stepper__step stepper__step--${state}`}
              aria-current={index === currentIndex ? 'step' : undefined}
            >
              {selectable ? (
                <button type="button" className="stepper__button" onClick={() => onStepSelect(index)}>
                  {content}
                </button>
              ) : (
                <span className="stepper__button stepper__button--static">{content}</span>
              )}
            </li>
          )
        })}
      </ol>
    </nav>
  )
}
