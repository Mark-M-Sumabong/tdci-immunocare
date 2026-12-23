import './communication.css'

type UnreadBadgeProps = {
  count: number
  /** Read instead of the number, e.g. "3 unread messages". */
  label: string
  /** Counts above this show as "99+". */
  max?: number
}

/** A small count of unread items; nothing when there are none. The number is shown, the label is read. */
export function UnreadBadge({ count, label, max = 99 }: UnreadBadgeProps) {
  if (count <= 0) {
    return null
  }
  return (
    <span className="unread-badge">
      <span aria-hidden="true">{count > max ? `${max}+` : count}</span>
      <span className="visually-hidden">{label}</span>
    </span>
  )
}
