import type { ReactNode } from 'react'
import { Check, X } from 'lucide-react'
import './HorizontalWorkflowTracker.css'

/** `stopped` marks the step where the workflow ended early, e.g. a rejected or cancelled request. */
export type WorkflowStepState = 'completed' | 'current' | 'upcoming' | 'stopped'

/** One step. Every visible text comes from the caller (translated). */
export type WorkflowStep = {
  id: string
  label: string
  state: WorkflowStepState
  /** A second line, e.g. the date it was reached, already formatted. */
  detail?: ReactNode
}

type HorizontalWorkflowTrackerProps = {
  steps: readonly WorkflowStep[]
  /** What screen readers hear for each state, e.g. { completed: 'completed', current: 'current step', ... }. */
  stateText: Record<WorkflowStepState, string>
  /** Names the list, e.g. "Request progress". */
  label: string
  className?: string
}

/**
 * A workflow's steps left to right as chevrons. The current step has aria-current="step", and every step's state is
 * spelled out for screen readers, so nothing depends on colour or shape alone. On narrow screens the steps stack.
 */
export function HorizontalWorkflowTracker({ steps, stateText, label, className }: HorizontalWorkflowTrackerProps) {
  return (
    <ol className={`workflow-tracker${className ? ` ${className}` : ''}`} aria-label={label}>
      {steps.map((step, index) => (
        <li
          key={step.id}
          className={`workflow-tracker__step workflow-tracker__step--${step.state}`}
          aria-current={step.state === 'current' || step.state === 'stopped' ? 'step' : undefined}
        >
          <span className="workflow-tracker__marker" aria-hidden="true">
            {step.state === 'completed' ? <Check size={14} strokeWidth={3} /> : null}
            {step.state === 'stopped' ? <X size={14} strokeWidth={3} /> : null}
            {step.state === 'current' || step.state === 'upcoming' ? index + 1 : null}
          </span>
          <span className="workflow-tracker__text">
            <span className="workflow-tracker__label">{step.label}</span>
            <span className="visually-hidden">, {stateText[step.state]}</span>
            {step.detail ? <span className="workflow-tracker__detail">{step.detail}</span> : null}
          </span>
        </li>
      ))}
    </ol>
  )
}
