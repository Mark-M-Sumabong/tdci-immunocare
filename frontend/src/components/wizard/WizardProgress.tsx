import './wizard.css'

type WizardProgressProps = {
  /** The step being shown, counted from 1. */
  current: number
  total: number
  /** The visible line, e.g. (current, total) => `Step ${current} of ${total}` (the default). */
  format?: (current: number, total: number) => string
  /** Optional second line, e.g. the current step's name. */
  detail?: string
}

/**
 * "Step 1 of 5" with a progress bar. The bar is a progressbar whose value text repeats the visible line, so screen
 * readers hear "Step 1 of 5" rather than a bare percentage.
 */
export function WizardProgress({ current, total, format = (step, steps) => `Step ${step} of ${steps}`, detail }: WizardProgressProps) {
  const safeTotal = Math.max(total, 1)
  const step = Math.min(Math.max(current, 1), safeTotal)
  const text = format(step, safeTotal)
  const percent = Math.round((step / safeTotal) * 100)

  return (
    <div className="wizard-progress">
      <div className="wizard-progress__text">
        <span className="wizard-progress__step">{text}</span>
        {detail ? <span className="wizard-progress__detail">{detail}</span> : null}
      </div>
      <div
        className="wizard-progress__track"
        role="progressbar"
        aria-label={text}
        aria-valuemin={1}
        aria-valuemax={safeTotal}
        aria-valuenow={step}
        aria-valuetext={text}
      >
        <span className="wizard-progress__bar" style={{ width: `${percent}%` }} />
      </div>
    </div>
  )
}
