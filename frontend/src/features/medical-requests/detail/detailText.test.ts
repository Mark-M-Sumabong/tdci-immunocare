import { describe, expect, it } from 'vitest'
import { varianceDaysText } from './detailText.ts'

describe('varianceDaysText', () => {
  it('is signed, and says "day" only for exactly one', () => {
    expect([-5, -1, -0.4, 0, 0.6, 1, 2.5].map(varianceDaysText)).toEqual([
      '−5.0 days',
      '−1.0 day',
      '−0.4 days',
      '0.0 days',
      '+0.6 days',
      '+1.0 day',
      '+2.5 days',
    ])
  })
})
