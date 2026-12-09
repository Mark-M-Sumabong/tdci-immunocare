import './ProgressMeter.css'

type ProgressMeterProps = {
  /** How many are done. */
  value: number
  /** Out of how many; 0 shows an empty bar. */
  max: number
  /** Names the bar for screen readers, e.g. "Examination progress". */
  label: string
  /** The visible summary, also read as the bar's value, e.g. "2 of 6 tests complete". */
  text: string
}

/**
 * "2 of 6 tests complete" with a bar. A progressbar with its value and its summary as text, so screen readers read
 * the summary rather than a bare percentage; the bar alone is never the only cue. Every text comes from the caller.
 */
export function ProgressMeter({ value, max, label, text }: ProgressMeterProps) {
  const bounded = Math.min(Math.max(value, 0), Math.max(max, 0))
  const percent = max > 0 ? Math.round((bounded / max) * 100) : 0
  return (
    <div className="progress-meter">
      <div
        className="progress-meter__track"
        role="progressbar"
        aria-label={label}
        aria-valuemin={0}
        aria-valuemax={Math.max(max, 0)}
        aria-valuenow={bounded}
        aria-valuetext={text}
      >
        <div className={`progress-meter__fill${percent === 100 ? ' progress-meter__fill--complete' : ''}`} style={{ width: `${percent}%` }} />
      </div>
      <p className="progress-meter__text">{text}</p>
    </div>
  )
}
