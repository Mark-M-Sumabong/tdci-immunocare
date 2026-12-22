import { describe, expect, it } from 'vitest'
import { coverageStatusBadge, hasNoEstimate, insightText } from './costText.ts'
import type { CostInsight, CostTabData } from './types.ts'

const insight = (key: string, params?: Record<string, string>): CostInsight => ({ key, tone: 'info', params })

describe('insightText', () => {
  it('formats amounts in the tab currency, percentages and dates', () => {
    expect(insightText(insight('covered-partial', { percent: '80.0', amount: '1560.00' }), 'PHP')).toBe(
      'The company pays 80.0%; the crew share is ₱1,560.00.',
    )
    expect(insightText(insight('exceeds-limit', { limit: '10000.00', amount: '250.50' }), 'PHP')).toBe(
      'Over the ₱10,000.00 limit by ₱250.50. The crew member pays the difference.',
    )
    expect(insightText(insight('within-benchmark', { min: '7500.00', max: '9000.00' }), 'PHP')).toBe(
      'Within the usual range for this purpose (₱7,500.00 – ₱9,000.00).',
    )
    expect(insightText(insight('estimate-changed', { from: '7800.00', to: '8600.00', date: '2026-12-15' }), 'PHP')).toBe(
      'The estimate changed from ₱7,800.00 to ₱8,600.00 after the clinic changed on Dec 15, 2026.',
    )
  })

  it('has a text for every key the server sends (C9)', () => {
    const keys = [
      'covered-full', 'covered-partial', 'self-pay', 'exceeds-limit', 'no-crew-share',
      'within-benchmark', 'above-benchmark', 'below-benchmark', 'components-unpriced', 'estimate-changed',
    ]
    for (const key of keys) {
      expect(insightText(insight(key, { count: '1', percent: '100.0' }), 'PHP'), key).not.toBe('')
    }
  })

  it('picks the singular or plural from the count', () => {
    expect(insightText(insight('components-unpriced', { count: '1', clinic: 'WellCare' }), 'PHP')).toBe('1 component has no price at WellCare.')
    expect(insightText(insight('components-unpriced', { count: '3', clinic: 'WellCare' }), 'PHP')).toBe('3 components have no price at WellCare.')
  })

  it('shows nothing for a key it doesn t know', () => {
    expect(insightText(insight('within-estimate', { amount: '300.00' }), 'PHP')).toBe('')
  })
})

describe('coverageStatusBadge', () => {
  it('gives each status its label and tone', () => {
    expect(coverageStatusBadge('Covered')).toEqual({ label: 'Covered', tone: 'success' })
    expect(coverageStatusBadge('PartiallyCovered')).toEqual({ label: 'Partially Covered', tone: 'info' })
    expect(coverageStatusBadge('ExceedsLimit')).toEqual({ label: 'Exceeds Limit', tone: 'danger' })
    expect(coverageStatusBadge('NotCovered')).toEqual({ label: 'Not Covered', tone: 'warning' })
  })

  it('shows an unknown status as it came, neutral', () => {
    expect(coverageStatusBadge('Disputed' as never)).toEqual({ label: 'Disputed', tone: 'neutral' })
  })
})

describe('hasNoEstimate', () => {
  const tab = (sections: CostTabData['sections']): CostTabData => ({ layout: 'default', basis: 'estimated', currency: 'PHP', sections })

  it('is true only when no section has data and none failed', () => {
    expect(hasNoEstimate(tab([{ type: 'costOverview' }, { type: 'costInsights' }]))).toBe(true)
    expect(hasNoEstimate(tab([{ type: 'costOverview' }, { type: 'costInsights', error: true }]))).toBe(false)
    expect(hasNoEstimate(tab([{ type: 'costInsights', data: { items: [] } }]))).toBe(false)
  })
})
