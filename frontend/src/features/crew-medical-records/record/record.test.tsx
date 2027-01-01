import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { Permission } from '../../../auth/permissions.ts'
import { RecordActions } from '../hub/RecordActions.tsx'
import { RecordNotices } from '../hub/RecordNotices.tsx'
import { RecordSection } from '../hub/RecordPreviewSections.tsx'
import { recordRights } from '../hub/recordRights.ts'
import { mockCrewRecordServices, sampleCrew } from '../services/recordsMocks.ts'
import { PREVIEW_TABS } from '../types.ts'
import { CrewRecordSummary } from './CrewRecordSummary.tsx'
import { readRecordTab, writeRecordTab } from './recordTab.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const nothing = () => undefined
const [ana, ben, , dan] = sampleCrew
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')
const actions = (crew: typeof ana, ...permissions: string[]) =>
  renderToStaticMarkup(<RecordActions crewId={crew.crewId} crew={crew} rights={recordRights(permissions)} onRequestUpdate={nothing} onRequestRenewal={nothing} />)

it('the address names the section, and an unknown one opens the first', () => {
  for (const tab of PREVIEW_TABS) expect(readRecordTab(writeRecordTab(tab))).toBe(tab)
  expect(writeRecordTab('certificates')).toBe('')
  expect(readRecordTab('?tab=secrets')).toBe('certificates')
})

it('the top says who it is and where the record stands', () => {
  const said = words(renderToStaticMarkup(<CrewRecordSummary crew={ben} />))
  expect(said).toContain('Bautista, Ben Crew ID CRW-00002')
  expect(said).toContain('MV Sample Horizon')
  expect(said).toContain('Next Expiry Jan 10, 2027')
  expect(words(renderToStaticMarkup(<CrewRecordSummary crew={dan} />))).toContain('Next Expiry None')
})

describe('the actions', () => {
  it('follow the permissions', () => {
    expect(words(actions(ana)).trim()).toBe('')
    const all = words(
      actions(ana, Permission.CrewRecordsViewClinical, Permission.CrewRecordsRequestUpdate, Permission.MedicalRequestsCreate, Permission.CrewRecordsGenerateSummary, Permission.CrewRecordsCreateClearance),
    )
    for (const name of ['Update Record', 'Request Renewal', 'Generate Medical Summary', 'Create Deployment Clearance']) expect(all).toContain(name)
    expect(all).not.toContain('Request Record Update')
  })

  it('never ask a colleague twice', () => {
    expect(actions(ana, Permission.CrewRecordsRequestUpdate)).not.toContain('disabled')
    expect(actions(dan, Permission.CrewRecordsRequestUpdate)).toMatch(/disabled/)
  })
})

describe('the sections', () => {
  const nobody = recordRights([])

  it('show a placeholder, and no value, without clinical access', async () => {
    const { preview } = mockCrewRecordServices()
    for (const tab of PREVIEW_TABS.slice(1)) {
      const answer = await preview.get(ana.crewId, tab)
      expect(words(renderToStaticMarkup(<RecordSection preview={{ ...answer, [tab]: { restricted: true } }} requestLinks={false} onView={nothing} />))).toContain('Restricted')
    }
  })

  it('say when the next review is, and let only an editor set it', async () => {
    const answer = { ...(await mockCrewRecordServices().preview.get(ana.crewId, 'certificates')), updateRequest: null, nextReview: null }
    const notices = (rights: typeof nobody) => words(renderToStaticMarkup(<RecordNotices crew={ana} value={answer} rights={rights} onCloseUpdate={nothing} onSetReview={nothing} />))
    expect(notices(nobody).trim()).toBe('')
    expect(notices(recordRights([Permission.CrewRecordsEdit]))).toContain('No next review set')
  })
})
