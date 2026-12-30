import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { Permission } from '../../auth/permissions.ts'
import { hasText } from '../../i18n/i18n.ts'
import { ComplianceBars } from '../dashboard/ComplianceBars.tsx'
import { certificateRights, pemeTabs } from './certificateRights.ts'
import { PemeFilterBar } from './PemeFilterBar.tsx'
import { PemeHeader } from './PemeHeader.tsx'
import {
  applyPemeChoice,
  applyTile,
  isPemeNarrowed,
  isTileShown,
  PEME_GROUPS,
  PEME_TILES,
  pemeFiltersOf,
  readPemeQuery,
  visibleWaits,
  writePemeQuery as write,
} from './pemeQuery.ts'
import { RulesView } from './PemeRulesPage.tsx'
import { PemeTable } from './PemeTable.tsx'
import { PemeTiles } from './PemeTiles.tsx'
import { mockCertificateServices, samplePemeCounts, samplePemes, sampleRules } from './services/certificateMocks.ts'
import { PEME_WAITS } from './types.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const TODAY = '2026-12-30'
const nothing = () => undefined
/** The words on the screen, without the markup. */
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')
const read = (search: string, canSeeOutcome = true) => readPemeQuery(search, canSeeOutcome)

describe('the PEME tab’s address', () => {
  it('keeps every filter, the order and the page', () => {
    const search = 'q=Aquino&waiting=any-review&clinic=5&appointment=custom&from=2027-01-01&to=2027-01-31&late=true&sort=-joining&page=3'
    expect(write(read(`?${search}`))).toBe(search)
    expect(write(read(''))).toBe('')
  })

  it('drops what it doesn’t know, and steps this user can’t tell apart', () => {
    expect(write(read('?waiting=x&clinic=-1&appointment=5d&late=1&sort=outcome&page=0'))).toBe('')
    expect(write(read('?waiting=release', false))).toBe('')
    expect(write(read('?waiting=under-review'))).toBe('')
    expect(write(read('?completed=true&waiting=results&late=true'))).toBe('completed=true')
  })
})

describe('the PEME filters', () => {
  it('ask for the steps of a group, never for one the server would refuse', () => {
    expect(pemeFiltersOf(read('?waiting=any-review'), TODAY, true).waiting).toBe('results,evaluation,release')
    expect(pemeFiltersOf(read('?waiting=any-review', false), TODAY, false).waiting).toBe('results,under-review')
    expect(Object.values(pemeFiltersOf(read(''), TODAY, true)).every((value) => value === undefined)).toBe(true)
  })

  it('count the appointment days from today', () => {
    expect(pemeFiltersOf(read('?appointment=7d'), TODAY, true)).toMatchObject({ appointmentFrom: '2026-12-30', appointmentTo: '2027-01-06' })
  })

  it('show open or completed ones, never a mix that can’t match', () => {
    expect(write(applyPemeChoice(read('?waiting=results&late=true&sort=since&clinic=5'), { completed: true }))).toBe('clinic=5&completed=true')
    expect(write(applyPemeChoice(read('?completed=true&clinic=5'), { step: 'results' }))).toBe('waiting=results&clinic=5')
    expect(isPemeNarrowed(read('?completed=true'))).toBe(true)
  })
})

describe('the PEME tiles', () => {
  const tiles = (search: string) => renderToStaticMarkup(<PemeTiles counts={samplePemeCounts} busy={false} query={read(search)} onApply={nothing} />)

  it('equal the rows they open', async () => {
    const services = mockCertificateServices()
    for (const figure of Object.keys(PEME_TILES) as (keyof typeof PEME_TILES)[]) {
      const query = applyTile(read('?q=x&completed=true&clinic=5'), PEME_TILES[figure])
      const { total } = await services.requests({ ...pemeFiltersOf(query, TODAY, true), sort: 'attention', page: 1, pageSize: 10 })
      expect([figure, total]).toEqual([figure, samplePemeCounts[figure]])
      expect(isTileShown(query, PEME_TILES[figure])).toBe(true)
    }
  })

  it('have missed appointments below, and mark only the one applied', () => {
    expect(words(tiles(''))).toContain('0 Clinic to Confirm 1 missed appointment')
    expect(tiles('').match(/aria-pressed="true"/g)).toHaveLength(1)
    expect(tiles('?waiting=missed')).not.toContain('aria-pressed="true"')
  })
})

describe('the PEME list', () => {
  const table = (completed: boolean, canSeeOutcome: boolean) =>
    renderToStaticMarkup(
      <PemeTable
        rows={samplePemes.filter((row) => (row.waitingFor === null) === completed)}
        total={6}
        page={1}
        pageSize={10}
        busy={false}
        sort="attention"
        onSort={nothing}
        onPage={nothing}
        completed={completed}
        canSeeOutcome={canSeeOutcome}
        empty="None"
      />,
    )

  it('says what each waits for, who acts and since when', () => {
    const html = table(false, true)
    expect(words(html)).toContain(
      'IMC-REQ-2026-000044 Aquino, Ana CRW-00001 · Oiler Harbor Sample Clinic Jan 4, 2027 09:30 AM 0 of 7 Appointment missed Crewing: rebook Dec 29, 2026 1 day Dec 29, 2026 Won’t finish in time Jan 11, 2027 In 12 days',
    )
    expect(words(html)).toContain('No clinic — — Waiting for approval Approver Dec 30, 2026 Since today')
    expect(html).toContain('href="/medical-requests/44"')
    expect(words(html)).not.toContain('Outcome')
  })

  it('has the outcome of completed ones only for those who may see it', () => {
    expect(words(table(true, true))).toContain('Dec 20, 2026 Conditionally Cleared Jun 20, 2027')
    expect(words(table(true, false))).not.toMatch(/Outcome|Cleared|Valid Until/)
  })

  it('offers only the steps this user can tell apart', () => {
    const bar = (canSeeOutcome: boolean) =>
      words(
        renderToStaticMarkup(
          <PemeFilterBar query={read('')} today={TODAY} canSeeOutcome={canSeeOutcome} options={null} optionsError={false} onChange={nothing} onReset={nothing} />,
        ),
      )
    expect(bar(true)).toContain('Further evaluation Ready to finalize')
    expect(bar(true)).not.toContain('Under medical review')
    expect(bar(false)).toContain('Under medical review')
    expect(bar(false)).not.toMatch(/Further evaluation|Ready to finalize/)
  })
})

describe('the rules', () => {
  it('say who needs what, and how long it lasts', () => {
    const said = words(renderToStaticMarkup(<RulesView rules={sampleRules} />))
    expect(said).toContain('Medical Certificate All crew Blocks joining As the medical clearance')
    expect(said).toContain('Only when: Flag state is Panama (PA) Assignment is not none Doesn’t block joining This rule can’t be read, so it never counts')
    expect(said).toContain('Drug & Alcohol Test Never required 1 month 12 months No')
    expect(said).toContain('Any other purpose 12 months 24 months PEME 24 months 24 months')
    expect(said).toContain('Readiness target 95%')
  })
})

describe('who gets what', () => {
  it('has a tab for each permission', () => {
    expect(pemeTabs([Permission.PemeView])).toEqual(['certificates'])
    expect(pemeTabs([Permission.PemeView, Permission.MedicalRequestsView])).toEqual(['certificates', 'requests'])
    expect(pemeTabs([Permission.PemeManage, Permission.MedicalRequestsView])).toEqual(['certificates', 'requests', 'rules'])
    const header = renderToStaticMarkup(<PemeHeader active="requests" permissions={[Permission.MedicalRequestsView]} />)
    expect(header).toMatch(/href="\/peme-certificates\/peme"[^>]*aria-current="page"/)
    expect(header).not.toContain('/peme-certificates/rules')
  })

  it('follows the server’s rule for outcomes', () => {
    expect(certificateRights([Permission.MedicalRequestsView]).canSeeOutcome).toBe(false)
    expect(certificateRights([Permission.MedicalRequestsViewClearance]).canSeeOutcome).toBe(true)
    expect(certificateRights([Permission.MedicalRequestsViewClinicalDocuments]).canSeeOutcome).toBe(true)
  })

  it('has View Details on the dashboard only with a page to open', () => {
    expect(renderToStaticMarkup(<ComplianceBars rates={[]} onViewDetails={nothing} />)).toContain('View Details')
    expect(renderToStaticMarkup(<ComplianceBars rates={[]} />)).not.toContain('View Details')
  })
})

it('every step has a text and someone who acts', () => {
  const keys = [...PEME_WAITS.flatMap((code) => [`waiting.${code}`, `actor.${code}`]), ...Object.keys(PEME_GROUPS).map((code) => `waiting.${code}`), ...Object.keys(PEME_TILES).map((code) => `tiles.${code}`)]
  expect(keys.filter((key) => !hasText(`peme.requests.${key}`))).toEqual([])
  expect(new Set([...visibleWaits(true), ...visibleWaits(false)]).size).toBe(PEME_WAITS.length)
})
