/**
 * Calendar dates as ISO strings ("2026-02-20") and months as "2026-02". They have no time zone: every calculation is
 * done in UTC, so a date never shifts by a day whatever the browser's zone.
 */

/** "2026-02" → its first day, "2026-02-01". */
export function firstOfMonth(month: string): string {
  return `${month}-01`
}

/** "2026-02-20" → "2026-02". */
export function monthOf(date: string): string {
  return date.slice(0, 7)
}

function toUtc(date: string): Date {
  return new Date(`${date}T00:00:00Z`)
}

function fromUtc(date: Date): string {
  return date.toISOString().slice(0, 10)
}

/** Whether the text is a real date written as YYYY-MM-DD. */
export function isIsoDate(text: string): boolean {
  return /^\d{4}-\d{2}-\d{2}$/.test(text) && !Number.isNaN(toUtc(text).getTime()) && fromUtc(toUtc(text)) === text
}

/** Whether the text is a month written as YYYY-MM. */
export function isIsoMonth(text: string): boolean {
  return /^\d{4}-(0[1-9]|1[0-2])$/.test(text)
}

export function addDays(date: string, days: number): string {
  const result = toUtc(date)
  result.setUTCDate(result.getUTCDate() + days)
  return fromUtc(result)
}

/** The month `months` after (or before) "2026-02"; e.g. addMonths("2026-12", 1) is "2027-01". */
export function addMonths(month: string, months: number): string {
  const [year, monthNumber] = month.split('-').map(Number)
  const index = year * 12 + (monthNumber - 1) + months
  return `${String(Math.floor(index / 12)).padStart(4, '0')}-${String((index % 12) + 1).padStart(2, '0')}`
}

/**
 * The same day of the month `months` away, kept within that month (Jan 31 plus one month is Feb 28 or 29), as the
 * PageUp and PageDown keys move in a date grid.
 */
export function addMonthsToDate(date: string, months: number): string {
  const month = addMonths(monthOf(date), months)
  const day = Math.min(Number(date.slice(8, 10)), daysInMonth(month))
  return `${month}-${String(day).padStart(2, '0')}`
}

export function daysInMonth(month: string): number {
  const [year, monthNumber] = month.split('-').map(Number)
  return new Date(Date.UTC(year, monthNumber, 0)).getUTCDate()
}

/** 0 = Sunday … 6 = Saturday. */
export function dayOfWeek(date: string): number {
  return toUtc(date).getUTCDay()
}

/** The weeks shown for a month: rows of 7 dates, null for the blank cells before the 1st and after the last day. */
export function monthWeeks(month: string, weekStartsOn: number): (string | null)[][] {
  const first = firstOfMonth(month)
  const leading = (dayOfWeek(first) - weekStartsOn + 7) % 7
  const cells: (string | null)[] = Array.from({ length: leading }, () => null)
  for (let day = 0; day < daysInMonth(month); day++) {
    cells.push(addDays(first, day))
  }

  while (cells.length % 7 !== 0) {
    cells.push(null)
  }

  const weeks: (string | null)[][] = []
  for (let i = 0; i < cells.length; i += 7) {
    weeks.push(cells.slice(i, i + 7))
  }

  return weeks
}

/** Formats a calendar date in UTC so the day stays the same, e.g. with { month: 'long', year: 'numeric' }. */
export function formatCalendarDate(date: string, options: Intl.DateTimeFormatOptions, locale?: string): string {
  return new Intl.DateTimeFormat(locale, { ...options, timeZone: 'UTC' }).format(toUtc(date))
}
