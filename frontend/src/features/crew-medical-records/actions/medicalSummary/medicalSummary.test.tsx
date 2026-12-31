import type { ReactElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { SessionContext, type Session } from '../../../../auth/sessionContext.ts'
import { Permission } from '../../../../auth/permissions.ts'
import { mockMedicalSummaryServices, sampleRecipients, sampleSummary, sampleSummaryContent, sampleSummaryPreview } from '../../services/summariesMocks.ts'
import { Recipients } from './ShareSummaryDialog.tsx'
import { checkForm, readMade, startForm, summaryValues, withTemplate, withType } from './summaryForm.ts'
import { SummaryReport } from './SummaryReport.tsx'
import { SummaryResult } from './SummaryResultPage.tsx'
import { SummarySetup } from './SummarySetupPage.tsx'
import { actionText, assessmentText, summaryInsightText } from './summaryText.ts'
import { SUMMARY_TYPES, type SummaryTemplate } from './types.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const TODAY = '2026-12-31'
const nothing = () => undefined
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')
const session = (permissions: string[]): Session => ({ user: { permissions, displayName: 'Robin Example' } }) as unknown as Session
const say = (element: ReactElement, permissions: string[] = []) => words(renderToStaticMarkup(<SessionContext.Provider value={session(permissions)}>{element}</SessionContext.Provider>))
/** Left untranslated, or with an unfilled value. */
const BROKEN = /crewMedicalRecords\.|\{\{|undefined|NaN/
const CLINICAL = /Sample restriction|Sample Clinic|SAMPLE-1|Dr\. Example|Vision Test|Hearing|Laboratory Results|Aug 1, 2026|CMR-/

const template: SummaryTemplate = { id: 1, name: 'Joining', type: 'deployment-readiness', sections: ['certificates', 'fit-to-work'], format: 'share', available: true }

describe('the setup’s choices', () => {
  const start = sampleSummaryPreview(true)
  const form = startForm(start)

  it('start with the server’s period and a full summary', () => {
    expect(form).toMatchObject({ type: 'full', from: '2025-12-31', to: TODAY, format: 'pdf' })
    expect(form.sections).toHaveLength(9)
    expect(checkForm(form, TODAY)).toEqual({})
  })

  it('leave out what a status-level user may not read', () => {
    const plain = startForm(sampleSummaryPreview(false))
    expect(plain.sections).toEqual(['personal-info', 'certificates', 'fit-to-work', 'immunizations', 'compliance-notes', 'insights'])
  })

  it('take another type’s sections, and a template without its period or notes', () => {
    expect(withType(form, 'certificates', start).sections).toEqual(['certificates', 'insights'])
    const typed = { ...form, from: '2026-01-01', notes: 'Checked' }
    expect(withTemplate(typed, template, true)).toEqual({ ...typed, type: template.type, sections: template.sections, format: 'share' })
    expect(withTemplate(typed, template, false).format).toBe('pdf')
  })

  it('are checked before they are sent', () => {
    expect(checkForm({ ...form, from: '', to: '2027-01-01', sections: [] }, TODAY)).toEqual({
      from: ['Choose the first day.'],
      to: ['Choose today or an earlier date.'],
      sections: ['Choose at least one section.'],
    })
    expect(checkForm({ ...form, from: TODAY, to: '2026-01-01' }, TODAY)).toEqual({ from: ['The first day must not be after the last day.'] })
    expect(summaryValues({ ...form, notes: '  ' }).notes).toBeNull()
  })

  it('are remembered once in the address', () => {
    expect(readMade('?made=print')).toBe('print')
    expect(readMade('?made=email')).toBeNull()
    expect(readMade('')).toBeNull()
  })
})

const as = (permissions: string[], element: ReactElement) => renderToStaticMarkup(<SessionContext.Provider value={session(permissions)}>{element}</SessionContext.Provider>)

describe('the setup page', () => {
  const setup = (clinical: boolean, permissions: string[]) => as(permissions, <SummarySetup start={sampleSummaryPreview(clinical)} services={mockMedicalSummaryServices({ clinical })} />)

  it('offers everything with clinical access', () => {
    const said = words(setup(true, [Permission.CrewRecordsShareSummary]))
    expect(said).not.toMatch(BROKEN)
    expect(said).toContain('Current Medical Status:')
    expect(said).toContain('Latest Exam Aug 1, 2026')
    expect(said).not.toContain('Needs access to clinical information')
  })

  it('locks the clinical type and sections, with the reason, and sharing without the right', () => {
    const html = setup(false, [])
    const said = words(html)
    expect(said).not.toMatch(BROKEN)
    // One type and three sections.
    expect(said.match(/Needs access to clinical information/g)).toHaveLength(4)
    expect(html).toMatch(/<input[^>]*disabled=""[^>]*value="medical-history"/)
    expect(html).toMatch(/<input[^>]*disabled=""[^>]*value="share"/)
    expect(said).toContain('Your role can’t share summaries.')
    expect(said).not.toContain('Latest Exam')
    expect(said).not.toMatch(CLINICAL)
  })
})

describe('a summary', () => {
  it('shows a clinical reader what the examination says', () => {
    const said = say(<SummaryReport content={sampleSummaryContent(true)} />)
    expect(said).not.toMatch(BROKEN)
    expect(said).toContain('PEME Result Fit with Restrictions · Aug 1, 2026')
    expect(said).toContain('Vision Test: Within limits')
    expect(said).toContain('Hearing Test: Needs review (flagged)')
    expect(said).toContain('ECG: Not recorded')
    expect(said).toContain('Medical Recommendation Fit for work within the restrictions above.')
    expect(said).toContain('Certificates & Validity Status 2 total')
    expect(said).toContain('Next Medical Renewal Jan 10, 2027 (10 days left)')
    expect(said).toContain('Medical exam done , done Aug 1, 2026')
  })

  it('shows a status-level reader the readiness and fitness only', () => {
    const said = say(<SummaryReport content={sampleSummaryContent(false, { restricted: ['examinations'] })} />)
    expect(said).not.toMatch(BROKEN)
    expect(said).not.toMatch(CLINICAL)
    expect(said).toContain('Overall Medical Readiness Ready with Restrictions Fit with Restrictions')
    expect(said).toContain('Overall Health Status Fit with Restrictions')
    expect(said).toContain('Left out, because it needs access to clinical information: PEME / Exams.')
    expect(said).not.toMatch(/PEME Result|Key Assessments|Recommendation/)
  })

  it('has only the chosen sections in the preview', () => {
    const said = say(<SummaryReport content={sampleSummaryContent(true)} sections={['certificates']} />)
    expect(said).toContain('Certificates & Validity Status')
    expect(said).not.toMatch(/Overall Medical Readiness|Overall Health Status|Insights|Oiler|PEME|Medical History|Compliance Notes|Attachments/)
  })

  it.each(SUMMARY_TYPES)('%s can be made at either level', async (type) => {
    for (const clinical of [true, false]) {
      const { summaries } = mockMedicalSummaryServices({ clinical })
      const start = await summaries.preview(2, null)
      if (!start.types.find((option) => option.code === type)?.available) {
        expect([type, clinical]).toEqual(['medical-history', false])
        continue
      }
      const values = summaryValues(withType(startForm(start), type, start))
      const made = await summaries.generate(2, values, 'key')
      // A retry with the same key is the same summary.
      expect(await summaries.generate(2, values, 'key')).toEqual(made)
      const said = say(<SummaryReport content={(await summaries.get(made.id)).content} />)
      expect(said).not.toMatch(BROKEN)
      if (!clinical) expect(said).not.toMatch(CLINICAL)
    }
  })
})

describe('the saved summary’s page', () => {
  const page = (clinical: boolean, changes = {}, made: 'share' | null = null) =>
    say(<SummaryResult summary={sampleSummary(clinical, changes)} made={made} services={mockMedicalSummaryServices({ clinical })} onShared={nothing} />)

  it('says it was generated only right after that', () => {
    expect(page(true)).not.toContain('Summary Generated Successfully')
    expect(page(true, {}, 'share')).toContain('Summary Generated Successfully MSU-2026-000004 is saved.')
  })

  it('offers what the reader may do', () => {
    const all = page(true, { notes: 'Checked' })
    expect(all).toMatch(/Share Internally Download PDF/)
    expect(all).toContain('Notes Checked')
    expect(all).toContain('Not shared with anyone yet.')
    const reader = page(false, { canDownload: false })
    expect(reader).not.toMatch(/Share Internally|Download PDF|Shared With| Notes (?!Compliance)/)
  })

  it('leads to a clearance only when it says ready, for those who may prepare one', () => {
    const { CrewRecordsCreateClearance, CrewRecordsViewClinical } = Permission
    const shown = (readiness: string, permissions: string[] = [CrewRecordsCreateClearance, CrewRecordsViewClinical]) => {
      const summary = sampleSummary(true)
      const content = { ...summary.content, fitness: { ...summary.content.fitness!, readiness } }
      return say(<SummaryResult summary={{ ...summary, content }} made={null} services={mockMedicalSummaryServices({ clinical: true })} onShared={nothing} />, permissions)
    }
    expect(shown('ready-for-onboarding')).toContain('Create Deployment Clearance')
    expect(shown('ready-with-restrictions')).toContain('Create Deployment Clearance')
    expect(shown('not-ready')).not.toContain('Create Deployment Clearance')
    expect(shown('ready-for-onboarding', [CrewRecordsCreateClearance])).not.toContain('Create Deployment Clearance')
  })

  it('claims nothing about the verification code', () => {
    expect(page(true)).not.toMatch(/verified|authentic|certified|compliant with/i)
  })
})

describe('sharing', () => {
  it('says what each colleague will see, and who has it already', async () => {
    const said = say(<Recipients users={[...sampleRecipients, { id: 10, name: 'Alex Again', clinical: true, shared: true }]} chosen={[]} onChange={nothing} />)
    expect(said).toContain('Sam Sample Sees the clinical details')
    expect(said).toContain('Terry Test Sees the status only, without clinical details')
    expect(said).toContain('Alex Again Has it already')
    expect(say(<Recipients users={[]} chosen={[]} onChange={nothing} />)).toContain('No other active user')
  })

  it('counts only who didn’t have it', async () => {
    const { summaries } = mockMedicalSummaryServices()
    const { id } = await summaries.generate(2, summaryValues(startForm(await summaries.preview(2, null))), 'key')
    expect(await summaries.share(id, [8])).toBe(1)
    expect(await summaries.share(id, [8, 9])).toBe(1)
    expect((await summaries.recipients(id)).every((user) => user.shared)).toBe(true)
  })
})

describe('the words', () => {
  it('cover every insight and action the server sends', () => {
    const values = { status: 'unfit', count: '2', total: '3', certificate: 'Medical Certificate', date: '2027-01-10', days: '1' }
    const codes = [
      'no-record', 'status-needs-attention', 'no-exam-in-period', 'no-findings-in-period', 'findings-in-period', 'flagged-results', 'certificate-problem',
      'all-certificates-valid', 'certificates-valid', 'certificate-expired', 'certificate-missing', 'upcoming-renewal', 'next-renewal',
    ]
    for (const code of codes) expect(summaryInsightText({ code, level: 'info', values })).not.toMatch(BROKEN)
    expect(summaryInsightText({ code: 'upcoming-renewal', level: 'info', values })).toBe('Medical Certificate is due for renewal by Jan 10, 2027 (1 day left).')
    expect(summaryInsightText({ code: 'findings-in-period', level: 'attention', values })).toBe('2 examinations with an Unfit or restricted outcome in this period.')
    expect(summaryInsightText({ code: 'something-new', level: 'info', values })).toBeNull()
    for (const code of ['renew', 'obtain', 'confirm', 'create-record', 'await-result', 'review-fitness']) expect(actionText({ code, certificate: 'X' })).not.toMatch(BROKEN)
    expect(actionText({ code: 'renew', certificate: 'X', due: '2027-01-10' })).toBe('Renew X (valid until Jan 10, 2027)')
  })

  it('don’t repeat a flag that is the result’s own name', () => {
    expect(assessmentText({ name: 'X', kind: 'Laboratory', resultName: 'Flagged', result: 'Flagged' })).toBe('Flagged')
    expect(assessmentText({ name: 'X', kind: 'Laboratory', resultName: null, result: 'Cleared' })).toBe('Cleared')
  })
})
