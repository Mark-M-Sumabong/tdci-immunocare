/**
 * Times on a named time zone's clock (e.g. a clinic's "Asia/Manila"), whatever the browser's own zone. Used where a
 * person enters a time that happened at the clinic: the check-in and a procedure's completed time
 * (medical-request-detail.md, M3, M4). Built on Intl only; no dependency.
 */

const partFormats = new Map<string, Intl.DateTimeFormat>()

function partsFormat(timeZone: string): Intl.DateTimeFormat {
  let format = partFormats.get(timeZone)
  if (!format) {
    format = new Intl.DateTimeFormat('en-US', {
      timeZone,
      hourCycle: 'h23',
      year: 'numeric',
      month: '2-digit',
      day: '2-digit',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
    })
    partFormats.set(timeZone, format)
  }

  return format
}

type WallClock = { year: number; month: number; day: number; hour: number; minute: number; second: number }

function wallClock(instant: Date, timeZone: string): WallClock {
  const parts = Object.fromEntries(partsFormat(timeZone).formatToParts(instant).map((part) => [part.type, part.value]))
  return {
    year: Number(parts.year),
    month: Number(parts.month),
    day: Number(parts.day),
    hour: Number(parts.hour),
    minute: Number(parts.minute),
    second: Number(parts.second),
  }
}

/** How far the zone's clock is ahead of UTC at that instant, in milliseconds. */
function offsetMs(instant: Date, timeZone: string): number {
  const clock = wallClock(instant, timeZone)
  const asUtc = Date.UTC(clock.year, clock.month - 1, clock.day, clock.hour, clock.minute, clock.second)
  return asUtc - Math.floor(instant.getTime() / 1000) * 1000
}

const pad = (value: number) => String(value).padStart(2, '0')

/**
 * The instant on the zone's clock as an `<input type="datetime-local">` value, e.g. "2026-12-15T10:05". Null for an
 * unparsable instant or an unknown zone.
 */
export function toZonedInputValue(instant: Date | string, timeZone: string): string | null {
  const date = typeof instant === 'string' ? new Date(instant) : instant
  if (Number.isNaN(date.getTime())) {
    return null
  }

  try {
    const clock = wallClock(date, timeZone)
    return `${clock.year}-${pad(clock.month)}-${pad(clock.day)}T${pad(clock.hour)}:${pad(clock.minute)}`
  } catch {
    return null
  }
}

/**
 * An `<input type="datetime-local">` value read on the zone's clock, as an ISO instant in UTC (what the API takes),
 * e.g. "2026-12-15T10:05" in Asia/Manila → "2026-12-15T02:05:00.000Z". Null when the value isn't a date and time or
 * the zone is unknown. A time skipped by a daylight-saving change moves forward by the change; a time that happens
 * twice takes the earlier.
 */
export function fromZonedInputValue(value: string, timeZone: string): string | null {
  const match = /^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2})$/.exec(value)
  if (!match) {
    return null
  }

  const [year, month, day, hour, minute] = match.slice(1).map(Number)
  const guess = Date.UTC(year, month - 1, day, hour, minute)
  try {
    // The offset at the guess, then again at the result, so a change of offset between the two is taken into account.
    const first = guess - offsetMs(new Date(guess), timeZone)
    const second = guess - offsetMs(new Date(first), timeZone)
    // A time that exists reads back unchanged; one skipped by a daylight-saving change doesn't, and then the first
    // result is the one after the change (02:30 that never happened → 03:30). A repeated time takes the earlier one.
    return new Date(toZonedInputValue(new Date(second), timeZone) === value ? second : first).toISOString()
  } catch {
    return null
  }
}

/** The calendar date on the zone's clock at that instant, as "YYYY-MM-DD"; null for an unknown zone. */
export function zonedDate(instant: Date, timeZone: string): string | null {
  return toZonedInputValue(instant, timeZone)?.slice(0, 10) ?? null
}
