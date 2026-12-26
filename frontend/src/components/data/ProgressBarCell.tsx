import './ProgressBarCell.css'

type ProgressBarCellProps = {
  /** 0 to 100. */
  percent: number
  /** Names the bar for screen readers, e.g. "Progress". */
  label: string
  /** Read as the bar's value, e.g. "4 of 6 steps". */
  text: string
}

/** A table cell's progress: a small bar and its percentage. `ProgressMeter` is the full-size one, with its summary. */
export function ProgressBarCell({ percent, label, text }: ProgressBarCellProps) {
  const bounded = Math.min(100, Math.max(0, Math.round(percent)))
  return (
    <div className="progress-cell" title={text}>
      <div
        className="progress-cell__track"
        role="progressbar"
        aria-label={label}
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={bounded}
        aria-valuetext={text}
      >
        <div className={`progress-cell__fill${bounded === 100 ? ' progress-cell__fill--complete' : ''}`} style={{ width: `${bounded}%` }} />
      </div>
      <span className="progress-cell__value" aria-hidden="true">
        {bounded}%
      </span>
    </div>
  )
}
