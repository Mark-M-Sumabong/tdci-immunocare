import { describe, expect, it, vi } from 'vitest'
import { appPaths } from '../../../routes/appRoute.ts'
import { sampleCertificate, sampleDraft, sampleOptions } from '../services/wizardMocks.ts'
import {
  addMonths,
  checkCertificate,
  checkStep,
  EMPTY_CERTIFICATE,
  expiryRule,
  EXTERNAL,
  firstUnfinished,
  inCategory,
  isUntouched,
  mergeValues,
  readWizardStart,
  replacementFor,
  stepsOf,
  stepValues,
  valuesOf,
} from './recordForm.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const TODAY = '2026-12-29'
const complete = sampleDraft('create', { purpose: 'Peme', coverage: ['Certificates'], examDate: '2026-12-01', clinicId: 5, clinicName: 'Sample Clinic', outcome: 'FitToWork' })
const [medical, vaccination, drugTest] = sampleOptions.certificateTypes

describe('opening the wizard', () => {
  it('reads what the address asks for, and falls back to a new record', () => {
    expect(readWizardStart('?draft=12&mode=update')).toEqual({ draftId: 12 })
    expect(readWizardStart('?mode=update&crew=8&entry=3')).toEqual({ draftId: null, mode: 'update', crewId: 8, entryId: 3 })
    expect(readWizardStart('?mode=other&crew=x')).toEqual({ draftId: null, mode: 'create', crewId: null, entryId: null })
  })

  it('writes the same addresses', () => {
    expect(appPaths.crewRecordNew()).toBe('/crew-medical-records/new')
    expect(appPaths.crewRecordNew({ draftId: 12 })).toBe('/crew-medical-records/new?draft=12')
    expect(readWizardStart(new URL(appPaths.crewRecordNew({ mode: 'certificates', crewId: 8 }), 'http://x').search)).toMatchObject({ mode: 'certificates', crewId: 8 })
    expect(appPaths.crewRecordInList(8, 'CRW-00008')).toBe('/crew-medical-records?q=CRW-00008&crew=8')
  })

  it('has three steps for an upload, five otherwise', () => {
    expect(stepsOf('certificates')).toEqual(['certificates', 'attachments', 'review'])
    expect(stepsOf('update')).toHaveLength(5)
  })

  it('goes on with a reopened draft where it stopped', () => {
    expect(firstUnfinished(sampleDraft(), TODAY)).toBe(0)
    expect(firstUnfinished(sampleDraft('create', { purpose: 'Peme', coverage: ['Certificates'] }), TODAY)).toBe(1)
    // The checks always come before the review.
    expect(firstUnfinished(complete, TODAY)).toBe(3)
    expect(firstUnfinished(sampleDraft('certificates'), TODAY)).toBe(0)
    expect(firstUnfinished(sampleDraft('certificates', { certificates: [sampleCertificate()] }), TODAY)).toBe(1)
  })

  it('drops a draft without asking only when nothing was entered', () => {
    const untouched = (draft: typeof complete) => isUntouched(draft, valuesOf(draft))
    expect(untouched(sampleDraft())).toBe(true)
    expect(untouched(sampleDraft('certificates'))).toBe(true)
    expect(untouched(sampleDraft('update'))).toBe(false)
    expect(untouched(complete)).toBe(false)
    expect(isUntouched(sampleDraft(), { ...valuesOf(sampleDraft()), notes: 'typed' })).toBe(false)
  })
})

describe('the steps', () => {
  it('need their fields', () => {
    const empty = sampleDraft()
    expect(Object.keys(checkStep('crew', valuesOf(empty), empty, TODAY))).toEqual(['purpose', 'coverage'])
    expect(Object.keys(checkStep('details', valuesOf(empty), empty, TODAY))).toEqual(['examDate', 'clinicId', 'outcome'])
    expect(checkStep('details', valuesOf(complete), complete, TODAY)).toEqual({})
    const other = { ...valuesOf(empty), purpose: 'Other', coverage: ['Other'] }
    expect(Object.keys(checkStep('crew', other, empty, TODAY))).toEqual(['purposeOtherText', 'coverageOtherText'])
  })

  it('need restrictions for Fit with Restrictions, a past exam date, and a physician for a license', () => {
    const values = { ...valuesOf(complete), outcome: 'FitWithRestrictions', examDate: '2026-12-30', physicianLicense: '1', clinic: EXTERNAL }
    expect(Object.keys(checkStep('details', values, complete, TODAY)).sort()).toEqual(['examDate', 'externalProvider', 'physicianName', 'restrictionSummary'])
  })

  it('take the exam from a linked request', () => {
    const linked = { ...valuesOf(sampleDraft()), request: { id: 7, number: 'MR-1', fixed: false, examDate: '2026-12-01', clinic: 'Sample Clinic', outcome: 'FitToWork' } }
    expect(checkStep('details', linked, sampleDraft(), TODAY)).toEqual({})
    expect(stepValues('details', linked)).toEqual({ medicalRequestId: 7, physicianName: null, physicianLicense: null, notes: null })
  })

  it('an upload needs a certificate, and a withdrawal its reason', () => {
    const upload = sampleDraft('certificates')
    expect(Object.keys(checkStep('certificates', valuesOf(upload), upload, TODAY))).toEqual(['certificates'])
    expect(Object.keys(checkStep('certificates', { ...valuesOf(complete), withdrawals: { 3: '' } }, complete, TODAY))).toEqual(['withdrawals'])
  })

  it('send only what applies', () => {
    const values = { ...valuesOf(complete), purposeOtherText: 'left over', restrictionSummary: 'left over', externalProvider: 'left over' }
    expect(stepValues('crew', values)).toEqual({ purpose: 'Peme', purposeOtherText: null, coverage: ['Certificates'], coverageOtherText: null })
    expect(stepValues('details', values)).toMatchObject({ clinicId: 5, externalProvider: null, restrictionSummary: null })
    expect(stepValues('details', { ...values, clinic: EXTERNAL })).toMatchObject({ clinicId: null, externalProvider: 'left over' })
    expect(stepValues('certificates', { ...values, withdrawals: { 3: 'not-applicable' } })).toEqual({ withdrawals: [{ certificateId: 3, reason: 'not-applicable' }] })
  })

  it('keep what isn’t saved yet when the server answers', () => {
    const typed = { ...valuesOf(complete), notes: 'typed', purpose: 'Renewal' }
    const merged = mergeValues({ ...complete, version: 2 }, typed, new Set(['details'] as const))
    expect([merged.notes, merged.purpose]).toEqual(['typed', 'Peme'])
  })
})

describe('a certificate', () => {
  it('counts months as the server does', () => {
    expect(addMonths('2026-01-31', 1)).toBe('2026-02-28')
    expect(addMonths('2027-08-31', 6)).toBe('2028-02-29')
    expect(addMonths('2026-12-29', 12)).toBe('2027-12-29')
  })

  it('gets its expiry from the rule of the record’s purpose', () => {
    expect(expiryRule(medical, '2026-12-01', 'Peme', sampleOptions)).toEqual({ usual: '2027-06-01', latest: '2027-12-01' })
    // A purpose without a rule of its own uses the company's.
    expect(expiryRule(medical, '2026-12-01', 'Other', sampleOptions)).toEqual({ usual: '2027-12-01', latest: '2028-12-01' })
    expect(expiryRule(vaccination, '2026-12-01', 'Peme', sampleOptions)).toEqual({ usual: null, latest: null })
    expect(expiryRule(medical, '', 'Peme', sampleOptions)).toEqual({ usual: null, latest: null })
  })

  it('needs its type, issuer, dates in order, and a result where one applies', () => {
    expect(Object.keys(checkCertificate(EMPTY_CERTIFICATE, undefined, null, TODAY))).toEqual(['typeCode', 'issuer', 'issuedOn'])
    const filled = { ...EMPTY_CERTIFICATE, typeCode: 'DRUG_ALCOHOL_TEST', issuer: 'Clinic', issuedOn: '2026-12-10', expiresOn: '2026-12-09' }
    expect(Object.keys(checkCertificate(filled, drugTest, null, TODAY))).toEqual(['expiresOn', 'outcome'])
    expect(checkCertificate({ ...filled, typeCode: 'MEDICAL_CERTIFICATE', expiresOn: '' }, medical, '2027-12-10', TODAY)).toEqual({})
  })

  it('replaces one of the same type, with its own number and dates', () => {
    const held = { ...sampleCertificate({ id: 77 }), hasFile: true, withdrawReason: null }
    expect(replacementFor(held)).toMatchObject({ typeCode: 'MEDICAL_CERTIFICATE', issuer: 'Sample Clinic', number: '', issuedOn: '', replacesCertificateId: 77 })
  })

  it('is in one kind of category, and in Required when the crew member needs it', () => {
    expect(inCategory('VACCINATION', 'vaccination', [])).toBe(true)
    expect(inCategory('SOMETHING_NEW', 'other', [])).toBe(true)
    expect(inCategory('VACCINATION', 'required', [])).toBe(false)
    expect(inCategory('VACCINATION', 'required', ['VACCINATION'])).toBe(true)
  })
})
