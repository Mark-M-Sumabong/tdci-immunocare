import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { Permission } from '../../auth/permissions.ts'
import { hasText } from '../../i18n/i18n.ts'
import { mockWorkforceServices, sampleRows, sampleSummary } from './services/workforceMocks.ts'
import { BLOCKERS, CERTIFICATE_STATUSES, JOINING_READINESS, PROGRESS, READINESS, WORKFORCE_PRESETS, type WorkforcePreset } from './types.ts'
import { VesselsCard } from './VesselsCard.tsx'
import { BlockersCard, JoiningWeeksCard, ReadinessDonutCard } from './WorkforceCharts.tsx'
import { WorkforceFilterBar } from './WorkforceFilterBar.tsx'
import { applyFigure, filtersOf, readWorkforceQuery, vesselFigure, weekFigure, type WorkforceQuery } from './workforceQuery.ts'
import { PanelActions, PanelSections } from './WorkforcePanel.tsx'
import { workforceRights } from './workforceRights.ts'
import { WorkforceTable } from './WorkforceTable.tsx'
import { WorkforceTiles } from './WorkforceTiles.tsx'
import { blockerText, daysText } from './workforceText.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const TODAY = sampleSummary.today
const nothing = () => undefined
/** The words on the screen, without the markup. */
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')

const tiles = (search = '', change: Partial<typeof sampleSummary> = {}) =>
  renderToStaticMarkup(
    <WorkforceTiles
      summary={{ value: { ...sampleSummary, ...change }, busy: false, error: null, retry: nothing }}
      query={readWorkforceQuery(search)}
      onApply={nothing}
      onShowOverdue={nothing}
    />,
  )
const table = (rows = sampleRows) =>
  renderToStaticMarkup(
    <WorkforceTable list={{ items: [...rows], total: rows.length, page: 1, pageSize: 10 }} busy={false} sort="attention" onSort={nothing} onPage={nothing} openId={null} onOpen={nothing} empty="Nobody" />,
  )

describe('the tiles', () => {
  it('show the figures', () => {
    const said = words(tiles())
    expect(said).toContain('2 Ready Now 50.0% of crew')
    expect(said).toContain('0 Ready to Join 0.0% of those joining')
    expect(said).toContain('1 planned joining date has passed.')
    expect(said).not.toContain('after joining')
    expect(words(tiles('', { marginDays: 30, overdue: 0 }))).toContain('Certificates must last 30 days after joining.')
    expect(words(tiles('', { overdue: 0 }))).not.toContain('passed')
  })

  it('mark the one that filters the list', () => {
    expect(tiles().match(/aria-pressed="true"/g)).toHaveLength(1)
    expect(tiles('?preset=needs-attention')).toMatch(/aria-pressed="true"[^>]*>(?:(?!<button).)*Needs Attention/)
    expect(tiles('?preset=joining-soon&joiningVessel=3')).not.toContain('aria-pressed="true"')
  })
})

describe('every figure', () => {
  const total = async (figure: Partial<WorkforceQuery>) =>
    (await mockWorkforceServices().list({ ...filtersOf(applyFigure(readWorkforceQuery('?q=x&position=Cook'), figure), TODAY), sort: 'attention', page: 1, pageSize: 10 })).total

  it('equals the rows it opens', async () => {
    const counts: Record<WorkforcePreset, number> = {
      'ready-now': sampleSummary.readyNow.count,
      'joining-soon': sampleSummary.joiningSoon,
      'ready-to-join': sampleSummary.readyToJoin.count,
      'needs-attention': sampleSummary.needsAttention,
      'expiring-soon': sampleSummary.expiringSoon,
    }
    for (const preset of WORKFORCE_PRESETS) expect(await total({ preset })).toBe(counts[preset])
    expect(await total({ onJoining: 'overdue' })).toBe(sampleSummary.overdue)
    for (const week of sampleSummary.weeks) expect(await total(weekFigure(week))).toBe(week.ready + week.notReady)
    const [horizon] = sampleSummary.vessels
    expect(await total(vesselFigure(horizon))).toBe(horizon.joiningSoon)
  })
})

describe('the cards', () => {
  it('show readiness against the target, and the blockers', () => {
    const donut = words(renderToStaticMarkup(<ReadinessDonutCard summary={sampleSummary} />))
    expect(donut).toContain('Not ready 2 50.0%')
    expect(donut).toContain('Target: 95% ready')
    expect(words(renderToStaticMarkup(<BlockersCard blockers={sampleSummary.blockers} />))).toContain('No medical record 1 33.3%')
  })

  it('name each week with its dates and both figures', () => {
    const html = renderToStaticMarkup(<JoiningWeeksCard weeks={sampleSummary.weeks} isShown={(week) => week.from === '2027-01-11'} onChoose={nothing} />)
    expect(html).toContain('aria-label="Jan 11 to Jan 17: 0 ready, 2 not ready"')
    expect(html.match(/aria-pressed="true"/g)).toHaveLength(1)
  })

  it('say when there is nothing', () => {
    const none = { ...sampleSummary, crew: 0 }
    expect(words(renderToStaticMarkup(<ReadinessDonutCard summary={none} />))).toContain('There is no active crew to count yet.')
    expect(words(renderToStaticMarkup(<BlockersCard blockers={[]} />))).toContain('Nothing is in anyone’s way.')
    expect(words(renderToStaticMarkup(<JoiningWeeksCard weeks={[]} isShown={() => false} onChoose={nothing} />))).toContain('No one is planned to join')
    expect(words(renderToStaticMarkup(<VesselsCard vessels={[]} shownId={null} onChoose={nothing} />))).toContain('No vessel has a planned joining.')
  })

  it('list the vessels and mark the one shown', () => {
    const html = renderToStaticMarkup(<VesselsCard vessels={sampleSummary.vessels} shownId={3} onChoose={nothing} />)
    expect(words(html)).toContain('MV Sample Horizon 2 0 2 Jan 11, 2027')
    expect(html.match(/aria-pressed="true"/g)).toHaveLength(1)
  })
})

describe('the crew list', () => {
  it('says what is in the way, who acts and what is in progress', () => {
    const said = words(table())
    expect(said).toContain('Bautista, Ben Needs Attention')
    expect(said).toContain('Not medically cleared Medical to act')
    expect(said).toContain('Medical Certificate ends Jan 5, 2027, before joining Crewing to act')
    expect(said).toContain('Won’t finish in time IMC-REQ-2026-000042 Clinic Scheduled · Target Jan 20, 2027')
    expect(said).toContain('Dec 27, 2026 3 days ago')
    expect(said).toContain('MV Sample Horizon Joining MV Sample Star On board')
  })

  it('shows no number or link for a request the user may not open', () => {
    const html = table(sampleRows.filter((row) => row.crewId === 4))
    expect(words(html)).toContain('In progress')
    expect(html).not.toContain('href')
  })

  it('offers its opening order on narrow screens', () => {
    expect(table()).toContain('<option value="attention" selected="">Needs attention first</option>')
  })
})

describe('the panel', () => {
  const [ben, carla, ana, dan] = sampleRows
  const sections = async (crewId: number) => renderToStaticMarkup(<PanelSections view={await mockWorkforceServices().crew(crewId)} />)
  const actions = (crew: (typeof sampleRows)[number], ...permissions: string[]) =>
    renderToStaticMarkup(<PanelActions crew={crew} rights={workforceRights(permissions)} onRequestMedical={nothing} />)
  const ALL = [Permission.MedicalRequestsCreate, Permission.CrewRecordsView]

  it('shows the deployment, blockers, requests and certificates', async () => {
    const said = words(await sections(carla.crewId))
    expect(said).toContain('On board MV Sample Star Joining MV Sample Horizon As Cook Joining date Jan 12, 2027 · In 13 days')
    expect(said).toContain('Medical Certificate ends Jan 5, 2027, before joining Crewing to act')
    expect(said).toContain('Won’t finish in time IMC-REQ-2026-000042 Clinic Scheduled')
    expect(said).toContain('Issued Jan 5, 2026 · Valid until Jan 5, 2027 Expiring')
    expect(said).toContain('Vaccination / Immunization Requirement to be confirmed Missing')
  })

  it('says when nothing is in the way, nothing is in progress, or the request is not theirs to see', async () => {
    const ready = words(await sections(ana.crewId))
    expect(ready).toContain('Nothing is in the way.')
    expect(ready).not.toContain('In progress')
    expect(words(await sections(ben.crewId))).toContain('No open request will fix this.')
    const hidden = await sections(dan.crewId)
    expect(hidden).toContain('You don’t have access to it.')
    expect(hidden).not.toContain('href')
  })

  it('offers only what the user may do', () => {
    expect(actions(ben)).toBe('')
    expect(words(actions(ben, ...ALL))).toBe(' Request Medical Open Medical Record ')
    expect(actions(ben, Permission.CrewRecordsView)).toContain('href="/crew-medical-records?q=CRW-00002&amp;crew=2"')
    expect(words(actions(carla, Permission.MedicalRequestsCreate))).toBe(' Open Request Request Renewal ')
    expect(words(actions(ana, Permission.MedicalRequestsCreate))).toBe(' Request Renewal ')
    expect(workforceRights([Permission.WorkforceView]).export).toBe(false)
    expect(workforceRights([Permission.WorkforceExport]).export).toBe(true)
  })
})

describe('the filters', () => {
  it('name the tile and vessel applied, and keep a choice whose name isn’t known', () => {
    const bar = (search: string, loaded = true) =>
      renderToStaticMarkup(
        <WorkforceFilterBar
          query={readWorkforceQuery(search)}
          today={TODAY}
          options={loaded ? { vessels: [{ id: 3, name: 'MV Sample Horizon' }], positions: ['Cook'] } : null}
          optionsError={false}
          onChange={nothing}
          onReset={nothing}
        />,
      )
    const said = words(bar('?preset=joining-soon&joiningVessel=3'))
    expect(said).toContain('Showing: Joining in 30 Days')
    expect(said).toContain('Showing: Joining MV Sample Horizon')
    expect(words(bar('?joiningVessel=3', false))).toContain('Showing: Joining one vessel')
    expect(bar('?position=Pumpman')).toContain('<option value="Pumpman" selected="">')
    expect(bar('?joining=custom&from=2027-01-01&to=2027-01-02')).toContain('value="2027-01-01"')
  })
})

describe('the texts', () => {
  it('exist for every code', () => {
    const keys = [
      ...READINESS.map((code) => `readiness.${code}`),
      ...JOINING_READINESS.map((code) => `onJoining.${code}`),
      ...BLOCKERS.map((code) => `blocker.${code}`),
      ...CERTIFICATE_STATUSES.map((code) => `certificateStatus.${code}`),
      ...PROGRESS.map((code) => `progress.${code}`),
      ...WORKFORCE_PRESETS.map((code) => `tiles.${code}`),
    ]
    expect(keys.filter((key) => !hasText(`workforce.${key}`))).toEqual([])
  })

  it('fall back to the general wording without a certificate or date', () => {
    expect(blockerText({ code: 'certificate-expired', certificate: 'Medical Certificate', expiresOn: '2026-06-01', actor: 'crewing' })).toBe('Medical Certificate expired on Jun 1, 2026')
    expect(blockerText({ code: 'certificate-expired', certificate: 'Medical Certificate', expiresOn: null, actor: 'crewing' })).toBe('Certificate expired')
    expect(blockerText({ code: 'certificate-missing', certificate: null, expiresOn: null, actor: 'medical' })).toBe('Certificate missing')
  })

  it('count the days', () => {
    expect([daysText(0), daysText(1), daysText(12), daysText(-1)]).toEqual(['Today', 'In 1 day', 'In 12 days', '1 day ago'])
  })
})
