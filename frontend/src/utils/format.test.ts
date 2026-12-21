import { describe, expect, it } from 'vitest'
import { formatCount, formatDate, formatMonth, formatOneDecimal, formatShare, formatTime, formatTimestampTime, percentOf } from './format.ts'

describe('numbers', () => {
  it('groups thousands and keeps one decimal', () => {
    expect(formatCount(1248)).toBe('1,248')
    expect(formatOneDecimal(3.2)).toBe('3.2')
    expect(formatOneDecimal(3)).toBe('3.0')
    expect(formatOneDecimal(78.66)).toBe('78.7')
  })

  it('has no percentage of nothing', () => {
    expect(percentOf(1, 4)).toBe(25)
    expect(percentOf(3, 0)).toBeNull()
    expect(formatShare(982, 1248)).toBe('78.7%')
    expect(formatShare(0, 0)).toBe('—')
  })
})

describe('dates and times', () => {
  // The tests run in Asia/Manila (UTC+8): a date read as UTC midnight would still be the same day here, so the
  // year boundary below is what would show a shift in a zone west of UTC; these helpers read dates as local.
  it('shows a date as written, never the day before', () => {
    expect(formatDate('2026-06-28')).toBe('Jun 28, 2026')
    expect(formatDate('2027-01-01')).toBe('Jan 1, 2027')
  })

  it('shows a month as written', () => {
    expect(formatMonth('2026-03')).toBe('Mar')
    expect(formatMonth('2026-12')).toBe('Dec')
  })

  it('shows a 24-hour time on a 12-hour clock with two-digit hours', () => {
    expect(formatTime('13:30')).toBe('01:30 PM')
    expect(formatTime('00:05')).toBe('12:05 AM')
  })

  it('shows an instant’s time in the computer’s zone', () => {
    expect(formatTimestampTime('2026-12-04T03:05:00Z')).toBe('11:05 AM')
  })
})
