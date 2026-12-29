import type { ReactElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { hasText } from '../../../i18n/i18n.ts'
import { ApiProblem } from '../../medical-requests/services/http.ts'
import { apiCertificatesService } from '../services/certificates.ts'
import { apiRecordDraftsService } from '../services/recordDrafts.ts'
import { mockRecordWizardServices, sampleCertificate, sampleDraft, sampleOptions, sampleValidation } from '../services/wizardMocks.ts'
import { recordValidationEn, recordWizardEn } from '../i18n/create.en.ts'
import { RecordCreatedDialog } from './RecordCreatedDialog.tsx'
import { EMPTY_CERTIFICATE, valuesOf } from './recordForm.ts'
import { canCreate, EMPTY_REVIEW } from './reviewForm.ts'
import type { KeptValidation, StepProps } from './StepProps.ts'
import { AttachmentsValidationStep } from './steps/AttachmentsValidationStep.tsx'
import { CertificatesStep } from './steps/CertificatesStep.tsx'
import { CrewInformationStep } from './steps/CrewInformationStep.tsx'
import { MedicalDetailsStep } from './steps/MedicalDetailsStep.tsx'
import { ReviewCreateStep } from './steps/ReviewCreateStep.tsx'
import { DRAFT_CERTIFICATE_STATUSES, READINESS_CODES, RECORD_OUTCOMES, WITHDRAWAL_REASONS, type RecordDraft } from './types.ts'
import { problemOf, type RecordWizard } from './useRecordWizard.ts'
import { checkLines, checkText, fileErrorText } from './wizardText.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const nothing = () => undefined
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')
const say = (element: ReactElement) => words(renderToStaticMarkup(element))

function propsFor(draft: RecordDraft, errors: RecordWizard['errors'] = {}): StepProps {
  const values = valuesOf(draft)
  const wizard: RecordWizard = {
    mode: draft.mode,
    draft,
    values,
    setValue: nothing,
    errors,
    unsaved: false,
    busy: null,
    problem: null,
    setProblem: nothing,
    savedAt: null,
    choose: nothing,
    save: async () => ({ saved: true, fix: null }),
    change: async () => undefined,
    reload: nothing,
    discard: async () => true,
    leaveDraft: async () => undefined,
  }
  return { wizard, draft, values, options: sampleOptions, services: mockRecordWizardServices(draft), today: '2026-12-29' }
}
const kept = (value: KeptValidation['value'], busy = false): KeptValidation => ({ value, busy, error: null, retry: nothing })
const filled = sampleDraft('create', {
  purpose: 'Other',
  purposeOtherText: 'Port state check',
  coverage: ['Certificates', 'HospitalizationIncident'],
  examDate: '2026-12-01',
  clinicId: 5,
  clinicName: 'Sample Clinic',
  outcome: 'FitWithRestrictions',
  restrictionSummary: 'Sample restriction',
  certificates: [sampleCertificate()],
})

afterEach(() => vi.unstubAllGlobals())

describe('the steps on the screen', () => {
  it('step 1 shows the crew data read-only, and only what ImmunoCare keeps', () => {
    const said = say(<CrewInformationStep {...propsFor(filled)} />)
    expect(said).toContain('Crew ID CRW-00002 Name Bautista, Ben Rank / Position Oiler Vessel / Assignment MV Sample Horizon Assignment Type Onboard')
    expect(said).toContain('Hospitalization / Incident (if any)')
    expect(said).toContain('Specify the purpose')
    expect(said).not.toMatch(/Nationality|Civil Status|Date of Birth|Gender|Employer/i)
  })

  it('step 1 of an update keeps the crew member', () => {
    expect(say(<CrewInformationStep {...propsFor(filled)} />)).toContain('Choose another crew member')
    const said = say(<CrewInformationStep {...propsFor(sampleDraft('update'))} />)
    expect(said).toContain('Record being updated CMR-2026-000001')
    expect(said).not.toContain('Choose another crew member')
  })

  it('step 2 asks for restrictions only where they apply, and shows a linked exam read-only', () => {
    expect(say(<MedicalDetailsStep {...propsFor(filled)} />)).toContain('Restriction Summary')
    expect(say(<MedicalDetailsStep {...propsFor(sampleDraft())} />)).not.toContain('Restriction Summary')
    const linked = renderToStaticMarkup(<MedicalDetailsStep {...propsFor({ ...filled, request: { id: 7, number: 'MR-2026-000007', fixed: true } })} />)
    expect(words(linked)).toContain('Medical Request MR-2026-000007 Date of Examination Dec 1, 2026')
    expect(linked).not.toContain('type="date"')
    expect(words(linked)).not.toContain('Remove the link')
  })

  it('step 3 counts the certificates and promises no OCR or authenticity check', () => {
    const said = say(<CertificatesStep {...propsFor(filled)} form={{ editing: null, values: EMPTY_CERTIFICATE }} onForm={nothing} />)
    expect(said).toContain('Uploaded Certificates (1) Medical Certificate Valid Issued Dec 1, 2026 · Expires Dec 1, 2027')
    expect(said).toContain('Manual entry')
    expect(said).toContain('OCR auto-fill (coming soon)')
    expect(said).toContain('Upload Certificate 1')
    expect(said).toContain('Vaccination / Immunization 0')
  })

  it('step 3 says when an empty expiry is filled in', () => {
    const values = { ...EMPTY_CERTIFICATE, typeCode: 'MEDICAL_CERTIFICATE', issuedOn: '2026-12-01' }
    expect(say(<CertificatesStep {...propsFor(filled)} form={{ editing: null, values }} onForm={nothing} />)).toContain('Left empty, it becomes Dec 1, 2027.')
  })

  it('step 3 withdraws certificates only in an update', () => {
    const held = { ...sampleCertificate({ id: 77 }), hasFile: false, withdrawReason: null }
    const step = (mode: 'create' | 'update', changes: Partial<RecordDraft> = {}) =>
      say(<CertificatesStep {...propsFor(sampleDraft(mode, { currentCertificates: [held], ...changes }))} form={{ editing: null, values: EMPTY_CERTIFICATE }} onForm={nothing} />)
    expect(step('create')).toContain('Certificates on File (1)')
    expect(step('create')).not.toContain('Withdraw ')
    expect(step('update')).toContain('Kept Replace Medical Certificate Withdraw Medical Certificate')
    expect(step('update', { certificates: [sampleCertificate({ replacesCertificateId: 77 })] })).toContain('Replaced by this record')
    expect(step('update', { currentCertificates: [{ ...held, withdrawReason: 'not-applicable' }] })).toContain('Reason for withdrawing')
  })

  it('step 4 shows the checks, problems first, and what they can’t tell', () => {
    const said = say(<AttachmentsValidationStep {...propsFor(filled)} validation={kept(sampleValidation('fail'))} />)
    expect(said).toContain('1 problem Problem: Vaccination / Immunization: nothing is on file for it. Passed: The dates are in order.')
    expect(said).toContain('They can’t tell whether a document is genuine or names the right person')
    expect(said).toContain('No hospitalization or incident to declare')
    expect(say(<AttachmentsValidationStep {...propsFor(sampleDraft())} validation={kept(null, true)} />)).not.toContain('No hospitalization')
  })

  it('step 5 sums up, and asks about the open update request', () => {
    const review = (draft: RecordDraft, validation: KeptValidation) =>
      say(<ReviewCreateStep {...propsFor(draft)} validation={validation} review={EMPTY_REVIEW} onReview={nothing} onStep={nothing} />)
    const said = review(filled, kept(sampleValidation('warn')))
    expect(said).toContain('Purpose of Record Port state check')
    expect(said).toContain('Ready to Create Record Validation Result Passed with warnings Record Completeness 100% Compliance Status Compliant Deployment Readiness Ready for Onboarding')
    expect(said).toContain('Record will be created and linked to crew medical records.')
    expect(said).not.toContain('update request')
    expect(review(filled, kept(sampleValidation('fail')))).toContain('Not Ready to Create Record Validation Result Failed Record Completeness 50% Compliance Status Not known yet')
    expect(review(filled, kept(null, true))).not.toContain('Ready to Create Record')
    expect(review({ ...filled, updateRequest: { id: 4, reasonCode: 'other', dueDate: '2027-01-05' } }, kept(sampleValidation()))).toContain(
      'Does this record fulfil the open update request?',
    )
  })

  it('the success dialog has the record’s details and ways on', () => {
    const created = { entryId: 9, recordNumber: 'CMR-2026-000002', crewId: 2, createdAt: '2026-12-29T03:00:00Z' }
    const said = say(<RecordCreatedDialog created={created} draft={filled} createdBy="Sam Sample" />)
    expect(said).toContain('Medical Record Created Successfully!')
    expect(said).toContain('Crew medical record has been created and saved in ImmunoCare.')
    expect(said).toContain('Medical Record ID CMR-2026-000002 Crew ID CRW-00002 Crew Name Bautista, Ben Record Type Port state check')
    expect(said).toContain('Created By Sam Sample View Record Create Another Record Go to Crew Medical Records')
  })
})

describe('creating', () => {
  it('waits for the checks, the confirmation and the update request’s answer', () => {
    const confirmed = { ...EMPTY_REVIEW, confirmed: true }
    expect(canCreate(confirmed, kept(sampleValidation()), false)).toBe(true)
    expect(canCreate(confirmed, kept(sampleValidation('warn')), false)).toBe(true)
    expect(canCreate(confirmed, kept(sampleValidation('fail')), false)).toBe(false)
    expect(canCreate(confirmed, kept(sampleValidation(), true), false)).toBe(false)
    expect(canCreate(confirmed, kept(null), false)).toBe(false)
    expect(canCreate(EMPTY_REVIEW, kept(sampleValidation()), false)).toBe(false)
    expect(canCreate(confirmed, kept(sampleValidation()), true)).toBe(false)
    expect(canCreate({ ...confirmed, fulfils: 'no' }, kept(sampleValidation()), true)).toBe(true)
  })

  it('says what went wrong with the draft', () => {
    const conflict = (code: string, existingRecord: ApiProblem['existingRecord'] = null) => problemOf(new ApiProblem('conflict', 409, 'x', { code, existingRecord }))
    expect(conflict('stale-version').kind).toBe('stale')
    expect(conflict('stale-record').kind).toBe('outdated')
    expect(conflict('record-exists', { entryId: 9, recordNumber: 'CMR-2026-000002' })).toMatchObject({ kind: 'exists', record: 'CMR-2026-000002' })
    expect(problemOf(new ApiProblem('validation', 400, 'x', { fieldErrors: { entryId: ['No record.'] } })).kind).toBe('no-record')
    expect(problemOf(new ApiProblem('not-found', 404, 'x')).kind).toBe('gone')
    expect(fileErrorText(new ApiProblem('validation', 400, 'x', { code: 'too-many-files' }))).toBe('A record can have at most 20 files.')
  })
})

describe('the texts', () => {
  it('name every code the API sends', () => {
    const codes: Record<string, readonly string[]> = {
      purpose: sampleOptions.purposes,
      coverage: Object.keys(recordWizardEn.coverage),
      'certificates.status': DRAFT_CERTIFICATE_STATUSES,
      'held.reasons': WITHDRAWAL_REASONS,
      readiness: READINESS_CODES,
      'review.results': ['pass', 'warn', 'fail'],
    }
    for (const [group, all] of Object.entries(codes)) {
      for (const code of all) expect(hasText(`crewMedicalRecords.create.${group}.${code}`), `${group}.${code}`).toBe(true)
    }
    for (const outcome of RECORD_OUTCOMES) expect(hasText(`crewMedicalRecords.outcome.${outcome}`)).toBe(true)
  })

  it('fill in every check’s names, and survive a new one', () => {
    const params = { type: 'VACCINATION', coverage: 'Vaccination', step: 'details', latest: '2027-06-01', record: 'CMR-2026-000001' }
    for (const [rule, messages] of Object.entries(recordValidationEn)) {
      for (const message of Object.keys(messages)) {
        const text = checkText({ key: `${rule}.${message}`, status: 'fail', params }, sampleOptions.certificateTypes)
        expect(text, `${rule}.${message}`).not.toMatch(/\{\{|VACCINATION|crewMedicalRecords/)
      }
    }
    expect(checkText({ key: 'new-rule.something', status: 'warn' }, [])).toBe('A check needs your attention.')
    expect(checkLines(sampleValidation('fail').checks).map((line) => line.status)).toEqual(['pass', 'fail'])
  })

  it('claim no OCR, AI or authenticity check', () => {
    const all = JSON.stringify([recordWizardEn, recordValidationEn])
    expect(all).not.toMatch(/\bAI\b|authentic/i)
    expect(all.match(/OCR[^"]*/g)).toEqual(['OCR auto-fill (coming soon)'])
  })
})

describe('the services', () => {
  const answer = (body: unknown, status = 200) => {
    const fetched = vi.fn<(url: string, init: RequestInit) => Promise<Response>>(async () => new Response(status === 204 ? null : JSON.stringify(body), { status }))
    vi.stubGlobal('fetch', fetched)
    return fetched
  }

  it('send a certificate as a form, without what is empty', async () => {
    const fetched = answer(sampleDraft())
    const file = new File(['%PDF-'], 'sample.pdf', { type: 'application/pdf' })
    await apiCertificatesService.change(12, 31, 4, { ...EMPTY_CERTIFICATE, typeCode: 'VACCINATION', issuer: ' Clinic ', issuedOn: '2026-12-01', file, removeFile: true })
    const [url, init] = fetched.mock.calls[0]
    expect([url, init.method]).toEqual(['/api/crew-medical-records/drafts/12/certificates/31', 'PATCH'])
    const form = init.body as FormData
    // A new file replaces the old one, so it isn't asked to be removed too.
    expect([...form.keys()].sort()).toEqual(['file', 'issuedOn', 'issuer', 'typeCode', 'version'])
    expect(form.get('issuer')).toBe('Clinic')
  })

  it('create with the attempt’s key, and discard without an answer body', async () => {
    const created = answer({ entryId: 9 })
    await apiRecordDraftsService.create(12, { version: 3, confirmed: true, notes: null, fulfilUpdateRequestId: 4 }, 'key-1')
    expect(new Headers(created.mock.calls[0][1].headers).get('Idempotency-Key')).toBe('key-1')
    answer(null, 204)
    await expect(apiRecordDraftsService.discard(12)).resolves.toBeUndefined()
  })

  it('keep the record a conflict names', async () => {
    answer({ code: 'record-exists', entryId: 9, recordNumber: 'CMR-2026-000002' }, 409)
    await expect(apiRecordDraftsService.get(12)).rejects.toMatchObject({ code: 'record-exists', existingRecord: { entryId: 9, recordNumber: 'CMR-2026-000002' } })
  })
})
