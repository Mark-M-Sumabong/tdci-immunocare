import './StatusBadge.css'

/** The colour family of a badge. The text says what the status is; the colour only supports it. */
export type StatusTone = 'neutral' | 'info' | 'success' | 'warning' | 'danger'

type StatusBadgeProps = {
  /** The status as text (translated), e.g. "Submitted – For Clinic Confirmation". */
  label: string
  tone: StatusTone
  /** Read before the label by screen readers, e.g. "Status:" when nothing visible names the badge. */
  prefix?: string
  className?: string
}

/**
 * A small rounded label for a status. The caller maps its own status values to a label and a tone (e.g. from a
 * config keyed by the API's status), so the component knows nothing about medical requests.
 */
export function StatusBadge({ label, tone, prefix, className }: StatusBadgeProps) {
  return (
    <span className={`ui-status-badge ui-status-badge--${tone}${className ? ` ${className}` : ''}`}>
      {prefix ? <span className="visually-hidden">{prefix} </span> : null}
      <span className="ui-status-badge__dot" aria-hidden="true" />
      {label}
    </span>
  )
}
