import type { ReactElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { EMPTY_CERTIFICATE, type CertificateValues } from '../../create/recordForm.ts'
import { EMPTY_REVIEW } from '../../create/reviewForm.ts'
import type { KeptValidation } from '../../create/StepProps.ts'
import type { RecordDraft } from '../../create/types.ts'
import { recordActionsEn } from '../../i18n/actions.en.ts'
import { sampleCertificate, sampleDraft, sampleOptions, sampleValidation } from '../../services/wizardMocks.ts'
import { CertificateDetailsStep } from './CertificateDetailsStep.tsx'
import { CompleteStep } from './CompleteStep.tsx'
import { SelectFileStep, type PickedFile } from './SelectFileStep.tsx'
import { changeCertificate, checkUpload, fileFormat, needsWizard, uploadChecks } from './uploadForm.ts'
import { ValidationComplianceStep } from './ValidationComplianceStep.tsx'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const TODAY = '2026-12-31'
const nothing = () => undefined
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')
const say = (element: ReactElement) => words(renderToStaticMarkup(element))
const picked: PickedFile = { file: new File(['%PDF-1.7'], 'sample.pdf', { type: 'application/pdf' }), format: 'PDF', url: 'blob:sample' }
const complete: CertificateValues = { ...EMPTY_CERTIFICATE, typeCode: 'MEDICAL_CERTIFICATE', issuer: 'Sample Clinic', number: 'S-1', issuedOn: '2026-12-01', expiresOn: '2027-12-01' }
const medical = sampleOptions.certificateTypes[0]
const vaccination = sampleOptions.certificateTypes[1]

describe('the file', () => {
  it('is known by its first bytes, not its name', async () => {
    const of = (...bytes: number[]) => fileFormat(new Blob([new Uint8Array(bytes)]))
    expect(await fileFormat(new File(['%PDF-1.7'], 'a.txt'))).toBe('PDF')
    expect(await of(0xff, 0xd8, 0xff, 0xe0)).toBe('JPG')
    expect(await of(0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a)).toBe('PNG')
    expect(await fileFormat(new File(['not a pdf'], 'real.pdf', { type: 'application/pdf' }))).toBeNull()
    expect(await of()).toBeNull()
  })

  it('is said to be ready with its type and size', () => {
    const step = (file: PickedFile | null, error?: string) =>
      say(<SelectFileStep picked={file} stored={null} checking={false} disabled={false} error={error} onFile={nothing} />)
    expect(step(picked)).toMatch(/File ready — PDF · 8 bytes · Valid format/)
    expect(step(null, 'Refused')).toContain('Refused')
    expect(step(null)).not.toContain('File ready')
  })
})

describe('the details', () => {
  it('fill in the expiry from the validity rules until another is typed', () => {
    const typed = changeCertificate(changeCertificate(EMPTY_CERTIFICATE, { typeCode: medical.code }, sampleOptions), { issuedOn: '2026-12-01' }, sampleOptions)
    expect(typed.expiresOn).toBe('2027-12-01')
    expect(changeCertificate(typed, { issuedOn: '2026-11-15' }, sampleOptions).expiresOn).toBe('2027-11-15')
    const own = changeCertificate(typed, { expiresOn: '2027-06-01' }, sampleOptions)
    expect(changeCertificate(own, { issuedOn: '2026-11-15' }, sampleOptions).expiresOn).toBe('2027-06-01')
    expect(changeCertificate(typed, { typeCode: vaccination.code }, sampleOptions).expiresOn).toBe('')
  })

  it('all have to be there to validate; a draft needs less', () => {
    const wrong = (values: CertificateValues, file: boolean, whole: boolean) =>
      Object.entries(checkUpload(values, values.typeCode === vaccination.code ? vaccination : medical, TODAY, file, whole)).flatMap(([field, messages]) => (messages ? [field] : []))
    expect(wrong(complete, true, true)).toEqual([])
    expect(wrong({ ...complete, number: ' ', expiresOn: '' }, false, true).sort()).toEqual(['expiresOn', 'file', 'number'])
    expect(wrong({ ...complete, number: '', expiresOn: '' }, false, false)).toEqual([])
    expect(wrong({ ...complete, expiresOn: '2026-01-01' }, true, false)).toEqual(['expiresOn'])
    expect(wrong({ ...complete, typeCode: vaccination.code, expiresOn: '' }, true, true)).toEqual([])
    expect(wrong(EMPTY_CERTIFICATE, true, false).sort()).toEqual(['issuedOn', 'issuer', 'typeCode'])
  })

  it('stand beside the file under an honest heading', () => {
    const html = renderToStaticMarkup(
      <CertificateDetailsStep picked={picked} stored={null} savedAt={null} values={complete} errors={{}} options={sampleOptions} today={TODAY} onChange={nothing} />,
    )
    expect(html).toContain('src="blob:sample"')
    expect(words(html)).toContain('Certificate Information')
    const stored = { fileName: 'sample.pdf', contentType: 'application/pdf', sizeBytes: 2048 }
    expect(say(<CertificateDetailsStep picked={null} stored={stored} savedAt={null} values={complete} errors={{}} options={sampleOptions} today={TODAY} onChange={nothing} />)).toContain(
      'Uploaded earlier A saved file can be opened once the upload is complete.',
    )
  })
})

describe('the result', () => {
  const kept = (value: KeptValidation['value']): KeptValidation => ({ value, busy: false, error: null, retry: nothing })
  const draft = sampleDraft('certificates', { certificates: [sampleCertificate()] })
  const step = (result: 'pass' | 'warn' | 'fail', of: RecordDraft = draft, asksUpdate = false) =>
    say(<ValidationComplianceStep draft={of} options={sampleOptions} validation={kept(sampleValidation(result))} review={EMPTY_REVIEW} asksUpdate={asksUpdate} onReview={nothing} />)

  it('reads Valid, Valid with warnings or Problem found', () => {
    expect(step('pass')).toContain('Validation Result Valid Compliance Status Compliant')
    expect(step('warn')).toContain('Validation Result Valid with warnings')
    expect(step('warn')).toContain('Vaccination / Immunization: it has expired already.')
    expect(step('fail')).toContain('Validation Result Problem found Compliance Status Not known yet')
    expect(step('fail')).toContain('Go back to Certificate Details and correct the problem.')
  })

  it('says what was compared, and what it can’t tell', () => {
    expect(step('pass')).toContain('Checked against company requirements for Oiler, MV Sample Horizon: nothing is missing.')
    expect(step('pass')).toContain('They can’t tell whether a document is genuine')
    expect(step('fail')).not.toContain('nothing is missing')
    const exam = { rule: 'same-exam', level: 'pass', messageKey: 'same-exam.ok', params: {} }
    expect(uploadChecks({ ...sampleValidation(), checks: [exam] }).map((check) => check.key)).toEqual(['details'])
  })

  it('asks about an open update request only when the user may close it', () => {
    const asked = { ...draft, updateRequest: { id: 4, reasonCode: 'other', dueDate: '2027-01-05' } }
    expect(step('pass', asked, true)).toContain('Does this record fulfil the open update request?')
    expect(step('pass', asked)).not.toContain('update request')
  })

  it('is confirmed with the record number', () => {
    const created = { entryId: 9, recordNumber: 'CMR-2026-000012', crewId: 2, createdAt: '2026-12-31T03:00:00Z' }
    expect(say(<CompleteStep created={created} draft={draft} validation={sampleValidation()} />)).toContain(
      'Record Number CMR-2026-000012 Crew Name Bautista, Ben (CRW-00002) Certificate Medical Certificate · SAMPLE-1 Expiry Date Dec 1, 2027 Compliance Status Compliant',
    )
  })
})

it('an older draft with more than one certificate, or supporting files, opens in the wizard', () => {
  expect(needsWizard(sampleDraft('certificates', { certificates: [sampleCertificate()] }))).toBe(false)
  expect(needsWizard(sampleDraft('certificates', { certificates: [sampleCertificate(), sampleCertificate({ id: 32 })] }))).toBe(true)
})

it('the texts claim no OCR, AI, authenticity or legal compliance', () => {
  expect(JSON.stringify(recordActionsEn.upload)).not.toMatch(/\bAI\b|OCR|authentic|genuine|verified|MLC|flag state/i)
})
