const wholeNumberFormat = new Intl.NumberFormat('en-US')
const oneDecimalFormat = new Intl.NumberFormat('en-US', { minimumFractionDigits: 1, maximumFractionDigits: 1 })

/** 1248 → "1,248" */
export function formatCount(value: number): string {
  return wholeNumberFormat.format(value)
}

/** 3.2 → "3.2" (always one decimal place) */
export function formatOneDecimal(value: number): string {
  return oneDecimalFormat.format(value)
}

/** part as a percentage of total, or null when total is 0. */
export function percentOf(part: number, total: number): number | null {
  return total > 0 ? (part / total) * 100 : null
}

const dateFormat = new Intl.DateTimeFormat('en-US', { month: 'short', day: 'numeric', year: 'numeric' })
const timeFormat = new Intl.DateTimeFormat('en-US', { hour: '2-digit', minute: '2-digit', hour12: true })

/** "2026-06-28" → a local Date at midnight (avoids the UTC shift of new Date("2026-06-28")). */
function parseIsoDate(isoDate: string): Date {
  const [year, month, day] = isoDate.split('-').map(Number)
  return new Date(year, month - 1, day)
}

/** "2026-06-28" → "Jun 28, 2026" */
export function formatDate(isoDate: string): string {
  return dateFormat.format(parseIsoDate(isoDate))
}

/** True when "2026-06-28" is today's date on this computer. */
export function isToday(isoDate: string): boolean {
  return parseIsoDate(isoDate).toDateString() === new Date().toDateString()
}

const monthFormat = new Intl.DateTimeFormat('en-US', { month: 'short' })

/** "2026-03" → "Mar" */
export function formatMonth(isoMonth: string): string {
  const [year, month] = isoMonth.split('-').map(Number)
  return monthFormat.format(new Date(year, month - 1, 1))
}

/** "13:30" → "01:30 PM" */
export function formatTime(time24: string): string {
  const [hours, minutes] = time24.split(':').map(Number)
  return timeFormat.format(new Date(2000, 0, 1, hours, minutes))
}

/** "2026-12-04T03:05:00Z" → "11:05 AM" in this computer's time zone. */
export function formatTimestampTime(isoTimestamp: string): string {
  return timeFormat.format(new Date(isoTimestamp))
}

/** 982 of 1248 → "78.7%", or "—" when total is 0. */
export function formatShare(part: number, total: number): string {
  const percent = percentOf(part, total)
  return percent === null ? '—' : `${formatOneDecimal(percent)}%`
}
