import { describe, expect, it } from 'vitest'
import { averageMetric, insightText, monthLabel, riskBadge, timelinessBadge, varianceParts, workingDays } from './slaText.ts'

describe('workingDays', () => {
  it('always shows one decimal', () => {
    expect(workingDays(3.6)).toBe('3.6 working days')
    expect(workingDays(5)).toBe('5.0 working days')
  })
})

describe('varianceParts', () => {
  it('is "on target" at zero', () => {
    expect(varianceParts(0)).toEqual({ value: '0.0', label: 'on target', direction: 'even' })
  })

  it('shows more days as slower, which is worse', () => {
    expect(varianceParts(1.5)).toEqual({ value: '+1.5', label: 'slower', direction: 'worse' })
  })

  it('shows fewer days as faster, which is better, with a real minus sign', () => {
    expect(varianceParts(-0.4)).toEqual({ value: '−0.4', label: 'faster', direction: 'better' })
  })
})

describe('badges', () => {
  it('gives each step timeliness its tone', () => {
    expect(timelinessBadge('OnTime').tone).toBe('success')
    expect(timelinessBadge('Late').tone).toBe('danger')
    expect(timelinessBadge('InProgress').tone).toBe('info')
    expect(timelinessBadge('NotStarted').tone).toBe('neutral')
  })

  it('gives each delay risk its tone', () => {
    expect(riskBadge('Low').tone).toBe('success')
    expect(riskBadge('Medium').tone).toBe('warning')
    expect(riskBadge('High').tone).toBe('danger')
  })
})

describe('insightText', () => {
  it('formats day counts from the API’s invariant numbers', () => {
    const text = insightText({ key: 'closed-breached', tone: 'danger', params: { days: '6.25', over: '1' } })

    expect(text).toBe('Completed in 6.3 working days: SLA missed by 1.0 working days.')
  })

  it('uses the "then" form only when there is a next step', () => {
    expect(insightText({ key: 'next-critical-steps', tone: 'info', params: { step: 'Examination' } })).toBe(
      'Next before the SLA stops: Examination.',
    )
    expect(insightText({ key: 'next-critical-steps', tone: 'info', params: { step: 'Examination', next: 'Results' } })).toBe(
      'Next before the SLA stops: Examination, then Results.',
    )
  })

  it('shows nothing for a key this version doesn’t know, never the raw key', () => {
    expect(insightText({ key: 'from-a-newer-server', tone: 'info', params: {} })).toBe('')
  })

  it('leaves a value that isn’t a number as it is', () => {
    expect(insightText({ key: 'at-risk', tone: 'warning', params: { days: 'n/a' } })).toBe('At risk: n/a working days left.')
  })
})

describe('monthLabel', () => {
  it('is the short month, with the year only when asked', () => {
    expect(monthLabel('2026-07', false)).toBe('Jul')
    expect(monthLabel('2027-01', true)).toBe('Jan 2027')
  })

  it('never shifts the month, whatever the time zone', () => {
    expect(monthLabel('2026-12', false)).toBe('Dec')
    expect(monthLabel('2026-01', false)).toBe('Jan')
  })

  it('returns anything that isn’t a month unchanged', () => {
    expect(monthLabel('soon', false)).toBe('soon')
  })
})

describe('averageMetric', () => {
  it('shows the average with the sample size', () => {
    expect(averageMetric({ averageDays: 1.2, sample: 14, notEnoughData: false })).toEqual({
      value: '1.2 working days',
      muted: false,
      count: '14 requests',
    })
  })

  it('shows "Not enough data", muted, below the minimum sample', () => {
    expect(averageMetric({ averageDays: 2, sample: 1, notEnoughData: true })).toEqual({
      value: 'Not enough data',
      muted: true,
      count: '1 request',
    })
    expect(averageMetric({ averageDays: null, sample: 0, notEnoughData: false }).muted).toBe(true)
  })
})
