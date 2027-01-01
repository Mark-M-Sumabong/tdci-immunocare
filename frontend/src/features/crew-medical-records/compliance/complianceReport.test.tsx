import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { Permission } from '../../../auth/permissions.ts'
import { hasText } from '../../../i18n/i18n.ts'
import { QuickAccessBar } from '../hub/QuickAccessBar.tsx'
import { recordRights } from '../hub/recordRights.ts'
import { mockComplianceServices, sampleAtRisk, sampleCrewCompliance, sampleReport, sampleReview } from '../services/complianceMocks.ts'
import { AtRiskRecordsTable } from './AtRiskRecordsTable.tsx'
import { ComplianceByVesselTable } from './ComplianceByVesselTable.tsx'
import { ComplianceInsightsCard } from './ComplianceInsightsCard.tsx'
import { EMPTY_REVIEW, queryOf, readComplianceQuery, readReviewForm, scopeOf, writeComplianceQuery } from './complianceQuery.ts'
import { complianceInsightText, daysLeftText, scopeText } from './complianceText.ts'
import { ComplianceTiles } from './ComplianceTiles.tsx'
import { CrewDetail } from './CrewComplianceDetailCard.tsx'
import { NextReviewBanner } from './NextReviewBanner.tsx'
import { OverallComplianceDonut } from './OverallComplianceDonut.tsx'
import { ReportActions } from './ReportActions.tsx'
import { COMPLIANCE_CATEGORIES } from './types.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const nothing = () => undefined
const TODAY = '2026-12-29'
const words = (node: React.ReactNode) =>
  renderToStaticMarkup(<>{node}</>)
    .replace(/<[^>]+>/g, ' ')
    .replace(/&#x27;/g, "'")
    .replace(/&amp;/g, '&')
    .replace(/\s+/g, ' ')

describe('the address', () => {
  it('keeps the filters, and drops what it doesn’t know', () => {
    const search = 'range=90d&vessel=none&certificate=DRUG_TEST&clinic=3&category=expiring-soon&page=2&crew=6'
    const query = readComplianceQuery(search, TODAY)
    expect(new URLSearchParams(writeComplianceQuery(query)).toString().split('&').sort()).toEqual(search.split('&').sort())
    expect(writeComplianceQuery(readComplianceQuery('range=x&vessel=-1&clinic=abc&category=fine&page=0', TODAY))).toBe('')
  })

  it('asks the API the same, and reads a stored scope back', () => {
    const query = readComplianceQuery('range=custom&from=2026-12-01&to=2026-12-20&vessel=20&category=compliant', TODAY)
    const scope = scopeOf(query, TODAY)
    expect(scope).toEqual({ from: '2026-12-01', to: '2026-12-20', vessel: '20', category: 'compliant' })
    expect(queryOf(scope, TODAY)).toEqual(query)
    // The last 30 days are the server's own, whatever this computer's date is.
    expect(scopeOf(readComplianceQuery('', TODAY), TODAY)).toEqual({})
  })
})

describe('the report', () => {
  it('shows the tiles with their trends', () => {
    const said = words(<ComplianceTiles report={sampleReport} busy={false} />)
    expect(said).toContain('16.7% Overall Compliance Rate Down 16.7 pts vs. previous period 1 of 6 crew. Target 95%')
    expect(said).toContain('4 Action Required / Non-Compliant Up 2 vs. previous period 66.7% of crew')
    expect(said).toContain('4.5 days Avg. Renewal Gap')
  })

  it('shows exclusive categories that add up, and a total row', () => {
    expect(words(<OverallComplianceDonut report={sampleReport} />)).toContain('16.7% Compliant (1 of 6)')
    expect(sampleReport.categories.reduce((sum, slice) => sum + slice.count, 0)).toBe(sampleReport.totalCrew)
    const vessels = words(<ComplianceByVesselTable vessels={sampleReport.vessels} total={sampleReport.vesselTotal} />)
    expect(vessels).toContain('No vessel 1 0 0 0 1 0.0% Total 6 1 1 2 2 16.7%')
    expect(words(<OverallComplianceDonut report={{ ...sampleReport, totalCrew: 0 }} />)).toContain('No crew matches these filters.')
  })

  it('words every insight, and promises no automated reminders', () => {
    expect([...sampleReport.insights, ...sampleReport.recommendations].map(complianceInsightText)).toEqual([
      'Overall compliance is at 16.7%. Down 16.7 points on the previous period.',
      '2 crew members have a required certificate expiring within 30 days.',
      'MV Sample Dawn has the lowest compliance (0.0%).',
      'Resolve the records of 2 crew members who are non-compliant.',
      'Renew the expiring certificates of 2 crew members first.',
      'Follow up with the clinics: 1 crew member with a certificate at risk has an open medical request.',
    ])
    expect(complianceInsightText({ code: 'new-one', tone: 'info' } as (typeof sampleReport.insights)[number])).toBeNull()
    expect(words(<ComplianceInsightsCard report={sampleReport} onShow={nothing} />)).not.toMatch(/reminder|\bAI\b/i)
    expect(words(<ComplianceInsightsCard report={sampleReport} onShow={nothing} />)).toContain('Show them')
    expect(words(<ComplianceInsightsCard report={sampleReport} />)).not.toContain('Show them')
  })

  it('lists who is at risk, with a renewal unless one is open', () => {
    const table = (renew?: () => void) =>
      words(
        <AtRiskRecordsTable
          list={{ value: { items: sampleAtRisk, total: 4, page: 1, pageSize: 10 }, busy: false, error: null, retry: nothing }}
          openId={null}
          onOpen={nothing}
          onPage={nothing}
          onRequestRenewal={renew}
        />,
      )
    expect(table(nothing)).toContain('Medical Certificate Dec 28, 2026 Expired 1 day ago Request open')
    expect(table(nothing).match(/Request Renewal/g)).toHaveLength(3)
    expect(table()).not.toContain('Request Renewal')
    expect([-5, 0, 1, 30].map(daysLeftText)).toEqual(['Expired 5 days ago', 'Expires today', '1 day', '30 days'])
  })

  it('shows one crew member’s readiness only', () => {
    const said = words(<CrewDetail crew={sampleCrewCompliance()} onRequestRenewal={nothing} />)
    expect(said).toContain('Flores, Finn Action Required · 66.7% Fit to Work')
    expect(said).toContain('Certificates valid 2 of 3')
    expect(said).toContain('Vaccination Dec 24, 2026 Expired')
    expect(said).not.toMatch(/diagnos|restriction|clinic|physician/i)
  })

  it('offers each action to those who may use it', () => {
    const actions = (...permissions: string[]) =>
      words(<ReportActions rights={recordRights(permissions)} busy={false} disabled={false} onExport={nothing} onPrint={nothing} onShare={nothing} onSchedule={nothing} />)
    expect(actions()).toBe(' Print Report Share Internally ')
    expect(actions(Permission.CrewRecordsExportCompliance, Permission.CrewRecordsScheduleReview)).toBe(' Export PDF Export CSV Print Report Share Internally Schedule Review ')
  })

  it('opens from Quick Access, or saves the file as before without its permission', () => {
    const bar = (...permissions: string[]) =>
      renderToStaticMarkup(
        <QuickAccessBar
          rights={recordRights(permissions)}
          crew={null}
          selected={0}
          total={4}
          busy={false}
          onUpload={nothing}
          onRequestUpdate={nothing}
          onExport={nothing}
          onReport={nothing}
          onHistory={nothing}
        />,
      )
    const link = 'href="/crew-medical-records/compliance"'
    expect(bar(Permission.CrewRecordsViewCompliance)).toContain(link)
    expect(bar(Permission.CrewRecordsExport)).toContain('Compliance Report')
    expect(bar(Permission.CrewRecordsExport)).not.toContain(link)
    expect(bar(Permission.CrewRecordsView)).not.toContain('Compliance Report')
  })
})

describe('a scheduled review', () => {
  it('needs a date, reviewers and short notes', () => {
    expect(readReviewForm(EMPTY_REVIEW, TODAY)).toEqual({ errors: { dueOn: 'dueOn', reviewers: 'reviewers' } })
    expect(readReviewForm({ dueOn: '2026-12-28', reviewers: ['7'], notes: 'x'.repeat(501) }, TODAY)).toEqual({ errors: { dueOn: 'dueOn', notes: 'notes' } })
    expect(readReviewForm({ dueOn: TODAY, reviewers: ['7', '9'], notes: '  ' }, TODAY)).toEqual({ input: { dueOn: TODAY, reviewerIds: [7, 9], notes: null } })
  })

  it('shows in the banner, and is closed only by those who may', () => {
    const banner = (changes: Parameters<typeof sampleReview>[0]) => words(<NextReviewBanner review={sampleReview(changes)} busy={false} onShow={nothing} onClose={nothing} />)
    expect(banner({})).toContain('Next compliance review: Jan 15, 2027')
    expect(banner({})).toContain('Mark as Done')
    expect(banner({ canClose: false })).not.toContain('Mark as Done')
    expect(banner({ overdue: true, dueOn: '2026-12-01' })).toContain('Compliance review overdue since Dec 1, 2026')
  })

  it('is planned once per attempt, and says what it covers', async () => {
    const { reviews, compliance } = mockComplianceServices()
    const input = { dueOn: '2027-02-01', reviewerIds: [7], notes: null, scope: {} }
    await reviews.schedule(input, 'same')
    await reviews.schedule(input, 'same')
    expect((await reviews.list()).items).toHaveLength(2)
    await reviews.close(3, 'complete', 1)
    expect((await reviews.list()).next?.dueOn).toBe('2027-02-01')
    const options = await compliance.filterOptions()
    expect(scopeText(readComplianceQuery('vessel=20&clinic=3&category=expiring-soon', TODAY), options)).toBe('MV Sample Dawn, Sample Clinic, Compliant – Expiring Soon')
    expect(scopeText(readComplianceQuery('', TODAY), options)).toBeNull()
  })
})

it('every category has a text', () => {
  for (const category of COMPLIANCE_CATEGORIES) {
    expect(hasText(`crewMedicalRecords.compliance.${category}`)).toBe(true)
  }
})
