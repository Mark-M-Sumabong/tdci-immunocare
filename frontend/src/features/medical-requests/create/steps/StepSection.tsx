import { useId, type ReactNode } from 'react'

type StepSectionProps = {
  title: string
  description?: string
  children?: ReactNode
}

/**
 * The frame of one wizard step: a section named by its heading. The heading carries data-step-heading so the page
 * can move keyboard focus to it when the step changes (screen readers then announce the new step).
 */
export function StepSection({ title, description, children }: StepSectionProps) {
  const headingId = useId()
  return (
    <section className="wizard-step" aria-labelledby={headingId}>
      <header className="wizard-step__header">
        <h2 id={headingId} className="wizard-step__title" tabIndex={-1} data-step-heading>
          {title}
        </h2>
        {description ? <p className="wizard-step__description">{description}</p> : null}
      </header>
      {children}
    </section>
  )
}
