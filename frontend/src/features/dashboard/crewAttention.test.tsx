import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { CrewAttention } from './CrewAttention.tsx'
import type { AttentionCrew } from './crewAttention.types.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const crew: AttentionCrew = {
  employeeNumber: 'CRW-00001',
  name: 'Dela Cruz, Mark',
  vessel: 'MV Test',
  joiningDate: '2027-01-02',
  daysToJoining: 3,
  blocker: { code: 'certificate-expired', certificate: 'Medical Certificate', expiresOn: '2026-06-01', actor: 'crewing' },
  progress: 'late',
}
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ')

describe('crew needing attention', () => {
  it('shows who, why, the progress and when they join', () => {
    const html = renderToStaticMarkup(<CrewAttention attention={{ totalCount: 1118, items: [crew] }} onViewAll={() => undefined} />)
    expect(html).toContain('>MD<')
    expect(words(html)).toContain('1,118 crew in total')
    expect(words(html)).toContain('Dela Cruz, Mark MV Test Medical Certificate expired on Jun 1, 2026 Won’t finish in time Jan 2, 2027 In 3 days')
    expect(html).toContain('View All')
  })

  it('gives only the number without access to Workforce Readiness', () => {
    const html = renderToStaticMarkup(<CrewAttention attention={{ totalCount: 118, items: null }} />)
    expect(words(html)).toContain('118 crew in total')
    expect(words(html)).toContain('Names are shown to users with access to Workforce Readiness.')
    expect(html).not.toContain('View All')
    expect(html).not.toContain('<table')
  })

  it('says when nobody needs attention', () => {
    expect(words(renderToStaticMarkup(<CrewAttention attention={{ totalCount: 0, items: [] }} />))).toContain('No one needs attention.')
  })
})
