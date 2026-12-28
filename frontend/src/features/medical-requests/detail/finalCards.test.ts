import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type { FinalDetails, FinalStatus } from '../types/requestDetail.ts'
import { FinalDetailsCard } from './finalCards.tsx'

// The card's imports reach the API client, which reads the page's address when it loads; the texts read the saved language.
vi.hoisted(() => {
  vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} })
  vi.stubGlobal('localStorage', { getItem: () => null, setItem: () => undefined })
  vi.stubGlobal('document', { documentElement: {} })
})

const render = (finalStatus: FinalStatus) =>
  renderToStaticMarkup(
    createElement(FinalDetailsCard, {
      requestId: 1,
      details: { finalStatus, clearedOn: '2026-12-10T05:00:00Z' } as FinalDetails,
      documents: [],
      service: {} as RequestDetailService,
    }),
  )

describe('FinalDetailsCard', () => {
  it.each(['cleared', 'cleared-with-restrictions'] as const)('says when the crew member was cleared: %s', (status) => {
    expect(render(status)).toContain('Cleared On')
    expect(render(status)).not.toContain('Decided On')
  })

  it('never says "Cleared On" for someone who was not cleared', () => {
    expect(render('not-cleared')).toContain('Decided On')
    expect(render('not-cleared')).not.toContain('Cleared On')
  })
})
