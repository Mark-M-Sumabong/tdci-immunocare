import './HorizontalBarList.css'

export type HorizontalBar = {
  id: string
  label: string
  /** The bar's length, 0–100; null draws none, e.g. when there is nothing to measure. */
  percent: number | null
  /** The figure as text, e.g. "77.8%" or "Not required". */
  value: string
  /** What the figure is made of, e.g. "7 of 9". */
  detail?: string
}

/** Labelled bars, one under another. The figures are text beside the bars, so nothing depends on seeing their length. */
export function HorizontalBarList({ bars, label }: { bars: readonly HorizontalBar[]; label: string }) {
  return (
    <ul className="bar-list" aria-label={label}>
      {bars.map((bar) => (
        <li key={bar.id} className="bar-list__item">
          <span className="bar-list__label">{bar.label}</span>
          <span className="bar-list__figures">
            <span className={bar.percent === null ? 'bar-list__detail' : 'bar-list__value'}>{bar.value}</span>
            {bar.detail ? <span className="bar-list__detail">{bar.detail}</span> : null}
          </span>
          <span className="bar-list__track" aria-hidden="true">
            {bar.percent === null ? null : <span className="bar-list__bar" style={{ width: `${Math.min(100, Math.max(0, bar.percent))}%` }} />}
          </span>
        </li>
      ))}
    </ul>
  )
}
