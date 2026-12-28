import './ProgressBarCell.css'

type ProgressBarCellProps = {
  /** 0 to 100. */
  percent: number
  /** Names the bar for screen readers, e.g. "Progress". */
  label: string
  /** Read as the bar's value, e.g. "4 of 6 steps". */
  text: string
  /** Shown beside the bar instead of the percentage, e.g. "4h left". */
  shown?: string
  /** `danger` for a limit that has passed. */
  tone?: 'normal' | 'danger'
}

/** A table cell's progress: a small bar and its percentage. `ProgressMeter` is the full-size one, with its summary. */
export function ProgressBarCell({ percent, label, text, shown, tone = 'normal' }: ProgressBarCellProps) {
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
        <div className={`progress-cell__fill${tone === 'danger' ? ' progress-cell__fill--danger' : bounded === 100 && shown === undefined ? ' progress-cell__fill--complete' : ''}`} style={{ width: `${bounded}%` }} />
      </div>
      <span className={`progress-cell__value${tone === 'danger' ? ' progress-cell__value--danger' : ''}`} aria-hidden="true">
        {shown ?? `${bounded}%`}
      </span>
    </div>
  )
}
