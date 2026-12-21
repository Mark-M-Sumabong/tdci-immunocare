import { describe, expect, it } from 'vitest'
import { fromZonedInputValue, toZonedInputValue, zonedDate } from './zonedDateTime.ts'

// The tests run with the browser zone set to Asia/Manila (vitest.config.ts); these helpers must ignore it.
describe('toZonedInputValue', () => {
  it('shows the instant on the given zone’s clock', () => {
    expect(toZonedInputValue('2026-12-15T02:05:00Z', 'Asia/Manila')).toBe('2026-12-15T10:05')
    expect(toZonedInputValue('2026-12-15T02:05:00Z', 'UTC')).toBe('2026-12-15T02:05')
    expect(toZonedInputValue(new Date('2026-12-15T02:05:00Z'), 'America/New_York')).toBe('2026-12-14T21:05')
  })

  it('is null for an unparsable instant or an unknown zone', () => {
    expect(toZonedInputValue('not a date', 'Asia/Manila')).toBeNull()
    expect(toZonedInputValue('2026-12-15T02:05:00Z', 'Mars/Olympus')).toBeNull()
  })
})

describe('fromZonedInputValue', () => {
  it('reads the value on the zone’s clock and returns the instant in UTC', () => {
    expect(fromZonedInputValue('2026-12-15T10:05', 'Asia/Manila')).toBe('2026-12-15T02:05:00.000Z')
    expect(fromZonedInputValue('2026-12-15T10:05', 'UTC')).toBe('2026-12-15T10:05:00.000Z')
  })

  it('crosses midnight back to the previous UTC day', () => {
    expect(fromZonedInputValue('2026-12-15T03:00', 'Asia/Manila')).toBe('2026-12-14T19:00:00.000Z')
  })

  it('round-trips with toZonedInputValue', () => {
    const iso = fromZonedInputValue('2026-07-01T23:59', 'Europe/London')

    expect(iso).toBe('2026-07-01T22:59:00.000Z')
    expect(toZonedInputValue(iso!, 'Europe/London')).toBe('2026-07-01T23:59')
  })

  it('moves a time skipped by a daylight-saving change forward by the change', () => {
    // New York skipped 02:00–03:00 on 8 March 2026: 02:30 never happened, so it means 03:30 EDT.
    expect(fromZonedInputValue('2026-03-08T02:30', 'America/New_York')).toBe('2026-03-08T07:30:00.000Z')
  })

  it('takes the earlier of a time that happened twice', () => {
    // New York repeated 01:00–02:00 on 1 November 2026; the first 01:30 was still EDT (UTC−4).
    expect(fromZonedInputValue('2026-11-01T01:30', 'America/New_York')).toBe('2026-11-01T05:30:00.000Z')
  })

  it('is null for a value that isn’t a date and time, or an unknown zone', () => {
    expect(fromZonedInputValue('2026-12-15', 'Asia/Manila')).toBeNull()
    expect(fromZonedInputValue('15/12/2026 10:05', 'Asia/Manila')).toBeNull()
    expect(fromZonedInputValue('2026-12-15T10:05', 'Mars/Olympus')).toBeNull()
  })
})

describe('zonedDate', () => {
  it('is the calendar date on the zone’s clock', () => {
    const instant = new Date('2026-12-15T20:00:00Z')

    expect(zonedDate(instant, 'Asia/Manila')).toBe('2026-12-16')
    expect(zonedDate(instant, 'UTC')).toBe('2026-12-15')
    expect(zonedDate(instant, 'Mars/Olympus')).toBeNull()
  })
})
