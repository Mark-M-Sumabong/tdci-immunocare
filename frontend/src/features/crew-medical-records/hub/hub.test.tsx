import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { Permission } from '../../../auth/permissions.ts'
import { hasText, t } from '../../../i18n/i18n.ts'
import { mockCrewRecordServices, sampleCrew, sampleDashboard, samplePreview } from '../services/recordsMocks.ts'
import { filterParameters } from '../services/records.ts'
import {
  CERTIFICATE_STATUSES,
  COMPLIANCE_RESULTS,
  EXPIRY_CHOICES,
  MEDICAL_STATUSES,
  PREVIEW_TABS,
  RECORD_PRESETS,
  type RecordPreset,
} from '../types.ts'
import { CertificateStatusBarsCard } from './CertificateStatusBarsCard.tsx'
import { ComplianceDonutCard } from './ComplianceDonutCard.tsx'
import { MedicalSummaryPrint } from './MedicalSummaryPrint.tsx'
import { QuickAccessBar } from './QuickAccessBar.tsx'
import { AttachmentsList, CertificatesList, ExaminationsList, HistoryList } from './RecordPreviewSections.tsx'
import { recordRights } from './recordRights.ts'
import { RecordsDashboardTiles } from './RecordsDashboardTiles.tsx'
import { readRecordsQuery } from './recordsQuery.ts'
import { countTrend, gapTrend, insightText, rateTrend, vesselText } from './recordsText.ts'
import { readUpdateForm } from './updateForm.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const nothing = () => undefined
const [ana, , , dan] = sampleCrew
/** The words on the screen, without the markup. */
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')

describe('the tiles and cards', () => {
  const tiles = (search = '') =>
    renderToStaticMarkup(
      <RecordsDashboardTiles dashboard={{ value: sampleDashboard, busy: false, error: null, retry: nothing }} query={readRecordsQuery(search, '2026-12-29')} onApply={nothing} />,
    )

  it('show the figures with their trends', () => {
    const said = words(tiles())
    expect(said).toContain('4 Total Crew Records Up 1 vs. previous period 3 with a record')
    expect(said).toContain('50.0% Fit-to-Work Rate Up 25.0 pts vs. previous period 2 of 4 crew')
    expect(said).toContain('4.5 days Avg. Renewal Gap Down 1.5 days vs. previous period 2 renewals in this period')
    expect(said).toContain('Trends compare Dec 29, 2026 with Nov 29, 2026')
  })

  it('mark the tile that filters the table', () => {
    expect(tiles().match(/aria-pressed="true"/g)).toHaveLength(1)
    expect(tiles('?preset=expiring-soon')).toMatch(/aria-pressed="true"[^>]*>(?:(?!<button).)*Expiring Soon/)
  })

  it('agree with the rows their filter opens', async () => {
    const { records } = mockCrewRecordServices()
    const counts: Record<RecordPreset, number> = {
      'valid-clearances': sampleDashboard.validClearances.count,
      'expiring-soon': sampleDashboard.expiringSoon.count,
      'pending-updates': sampleDashboard.pendingUpdates.count,
      'fit-to-work': sampleDashboard.fitToWork.count,
      'review-due': 0,
    }
    for (const preset of RECORD_PRESETS) {
      expect((await records.list({ preset, sort: 'name', page: 1, pageSize: 10 })).total).toBe(counts[preset])
    }
  })

  it('show compliance against the target, and a type nobody needs as not required', () => {
    const donut = words(renderToStaticMarkup(<ComplianceDonutCard dashboard={sampleDashboard} />))
    expect(donut).toContain('Target compliance: 95%')
    expect(donut).toContain('Non-Compliant 2 50.0%')
    const bars = words(renderToStaticMarkup(<CertificateStatusBarsCard certificates={sampleDashboard.certificates} />))
    expect(bars).toContain('Medical Certificate 50.0% 2 of 4')
    expect(bars).toContain('Vaccination / Immunization Not required')
  })

  it('say no change, and nothing where there is nothing to compare', () => {
    expect(countTrend(sampleDashboard.validClearances)).toEqual({ direction: 'flat', text: 'No change', spoken: '' })
    expect(rateTrend({ count: 0, percent: null, trend: { current: 0, previous: 0, change: 0, changePoints: null } })).toBeUndefined()
    expect(gapTrend({ averageDays: 1, renewals: 1, previousAverageDays: null, previousRenewals: 0, changeDays: null })).toBeUndefined()
  })

  it('word every insight', () => {
    expect(insightText({ code: 'overall-compliance', tone: 'warning', percent: 33.3, changePoints: -11.1 }, 95)).toBe(
      'Overall record compliance is at 33.3%. The target is 95%. Down 11.1 points on the previous period.',
    )
    expect(insightText({ code: 'expiring-soon', tone: 'warning', count: 1 }, 95)).toBe('1 crew member has a certificate expiring within 30 days.')
    expect(insightText({ code: 'pending-updates', tone: 'info', count: 1200 }, 95)).toBe('Review 1,200 pending updates to avoid lapses.')
    expect(insightText({ code: 'non-compliant', tone: 'critical', count: 2 }, 95)).toBe('2 crew members are non-compliant.')
    expect(insightText({ code: 'no-critical-issues', tone: 'positive' }, 95)).toBe('No critical record issues detected.')
    expect(insightText({ code: 'something-new', tone: 'info' }, 95)).toBeNull()
  })
})

describe('the preview’s tabs', () => {
  const tab = (id: (typeof PREVIEW_TABS)[number], clinical: boolean) => {
    const preview = samplePreview(ana, id, clinical)
    return words(
      renderToStaticMarkup(
        <>
          {preview.certificates ? <CertificatesList certificates={preview.certificates} onView={nothing} /> : null}
          {preview.history ? <HistoryList tab={preview.history} /> : null}
          {preview.examinations ? <ExaminationsList tab={preview.examinations} requestLinks /> : null}
          {preview.attachments ? <AttachmentsList tab={preview.attachments} onView={nothing} /> : null}
        </>,
      ),
    )
  }

  it('show the status level without clinical access, and a placeholder for the rest', () => {
    const certificates = tab('certificates', false)
    expect(certificates).toContain('Medical Certificate Valid Aug 1, 2026 Aug 1, 2027')
    expect(certificates).toContain('Fit-to-Work Clearance Missing — —')
    expect(certificates).not.toMatch(/Sample Clinic|SAMPLE-1|View file/)
    for (const id of ['history', 'examinations', 'attachments'] as const) {
      expect(tab(id, false)).toContain('This part holds clinical details.')
    }
  })

  it('show everything with clinical access', () => {
    expect(tab('certificates', true)).toContain('Medical Certificate No. SAMPLE-1 · Issued by Sample Clinic View file')
    expect(tab('history', true)).toContain('Restrictions Sample restriction')
    expect(tab('examinations', true)).toMatch(/Sample Test Sample result · Flagged Open medical request/)
    expect(tab('attachments', true)).toContain('sample-results.pdf View file Laboratory Results · Laboratory tests · CMR-2026-000001 · 2 kB')
  })

  it('say when there is nothing', () => {
    expect(renderToStaticMarkup(<HistoryList tab={{ restricted: false, items: [] }} />)).toContain('There is no medical history yet.')
  })
})

describe('the printed summary', () => {
  it('has the clinical parts only with clinical access', async () => {
    const print = async (clinical: boolean) =>
      words(renderToStaticMarkup(<MedicalSummaryPrint summary={await mockCrewRecordServices({ clinical }).preview.summary(ana.crewId)} />))
    expect(await print(true)).toMatch(/Sample restriction/)
    const plain = await print(false)
    expect(plain).toContain('Aquino, Ana')
    expect(plain).toContain('clinical details are left out')
    expect(plain).not.toMatch(/Sample restriction|Sample Test|Sample Clinic|Restricted/)
  })
})

describe('Quick Access', () => {
  const bar = (permissions: string[], crew = ana as typeof ana | null, selected = 0) =>
    renderToStaticMarkup(
      <QuickAccessBar
        rights={recordRights(permissions)}
        crew={crew}
        selected={selected}
        total={4}
        busy={false}
        onUpload={nothing}
        onRequestUpdate={nothing}
        onSummary={nothing}
        onExport={nothing}
        onReport={nothing}
        onHistory={nothing}
      />,
    )

  it('offers only what the user may do', () => {
    expect(words(bar([Permission.CrewRecordsView]))).toMatch(/^ Quick Access For Aquino, Ana Medical History Review $/)
    expect(words(bar([Permission.CrewRecordsExport], ana, 2))).toContain('Generate Medical Summary Export Selected (2) Compliance Report')
    expect(words(bar([Permission.CrewRecordsRequestUpdate]))).toContain('Request Record Update Medical History Review')
  })

  it('opens the wizard for the chosen crew member, or lets it ask', () => {
    const permissions = [Permission.CrewRecordsEdit, Permission.CrewRecordsViewClinical]
    expect(bar(permissions)).toContain('href="/crew-medical-records/new?crew=1"')
    expect(bar(permissions, null)).toContain('href="/crew-medical-records/new"')
    // The wizard shows clinical details, so the right to edit alone isn't enough.
    expect(words(bar([Permission.CrewRecordsEdit]))).not.toContain('Create Medical Record')
  })

  it('offers Upload Certificate to editors and uploaders, always with clinical access', () => {
    const { CrewRecordsEdit, CrewRecordsViewClinical, CrewRecordsUploadCertificate } = Permission
    expect(words(bar([CrewRecordsEdit, CrewRecordsViewClinical]))).toContain('Upload Certificate')
    const uploader = words(bar([CrewRecordsUploadCertificate, CrewRecordsViewClinical]))
    expect(uploader).toContain('Upload Certificate')
    expect(uploader).not.toContain('Create Medical Record')
    expect(words(bar([CrewRecordsUploadCertificate]))).not.toContain('Upload Certificate')
  })

  it('asks for a crew member first, and never for a second update', () => {
    const permissions = [Permission.CrewRecordsRequestUpdate, Permission.CrewRecordsExport]
    expect(words(bar(permissions, null)).match(/Open or select one crew member first/g)).toHaveLength(2)
    expect(words(bar(permissions, dan))).toContain('An update is already requested for this crew member')
  })
})

describe('Request Record Update', () => {
  it('needs a reason and a person, and a due date that isn’t past', () => {
    expect(readUpdateForm({ reasonCode: '', dueDate: '2026-12-28', assigneeUserId: '' }, '2026-12-29')).toEqual({
      errors: {
        reasonCode: 'Choose why the record needs an update.',
        dueDate: 'Choose today or a later date.',
        assigneeUserId: 'Choose who should update the record.',
      },
    })
    expect(readUpdateForm({ reasonCode: 'other', dueDate: '', assigneeUserId: '9' }, '2026-12-29')).toEqual({
      input: { reasonCode: 'other', dueDate: null, assigneeUserId: 9 },
    })
  })
})

it('the list and the export send the same filters', () => {
  expect(filterParameters({ q: ' ana ', status: 'unfit', preset: 'fit-to-work' })).toMatchObject({ q: 'ana', status: 'unfit', preset: 'fit-to-work' })
})

it('every code has a text', () => {
  const groups: Record<string, readonly string[]> = {
    medicalStatus: MEDICAL_STATUSES,
    compliance: COMPLIANCE_RESULTS,
    certificateStatus: CERTIFICATE_STATUSES,
    'hub.filters.expiryChoice': EXPIRY_CHOICES,
    'hub.preview.tabs': PREVIEW_TABS,
  }
  for (const [group, codes] of Object.entries(groups)) {
    for (const code of codes) expect(hasText(`crewMedicalRecords.${group}.${code}`), `${group}.${code}`).toBe(true)
  }
  expect(vesselText(null)).toBe(t('crewMedicalRecords.assignment.none'))
})
