import type { ReactElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { recordRights } from '../../hub/recordRights.ts'
import { recordActionsEn } from '../../i18n/actions.en.ts'
import { mockRecordUpdateServices, sampleSubmitted, sampleUpdate, sampleUpdateOptions } from '../../services/recordUpdatesMocks.ts'
import { sampleOptions, sampleValidation } from '../../services/wizardMocks.ts'
import { AttachDocumentsStep } from './AttachDocumentsStep.tsx'
import { CompleteStep } from './CompleteStep.tsx'
import { RequestDetailsStep } from './RequestDetailsStep.tsx'
import { ReviewSubmitStep } from './ReviewSubmitStep.tsx'
import type { RecordUpdate, UpdateType } from './types.ts'
import {
  checkChoice,
  checkInformation,
  checkRequest,
  firstOpenStep,
  informationForm,
  informationValues,
  insights,
  readUpdateStart,
  recordsFor,
  requestForm,
  typedFields,
  updateChecks,
  type InformationForm,
} from './updateForm.ts'
import { UpdateInformationStep } from './UpdateInformationStep.tsx'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const TODAY = '2026-12-31'
const nothing = () => undefined
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')
const say = (element: ReactElement) => words(renderToStaticMarkup(element))
const wrong = (errors: Record<string, unknown>) => Object.keys(errors).filter((field) => errors[field])

const exam = (editable = true): RecordUpdate => {
  const value = (name: string, now: string | null, can = editable) => ({ field: name, current: now, updated: now, changed: false, editable: can })
  return sampleUpdate({
    type: 'correct',
    subject: { kind: 'examination', id: 1, name: null, recordNumber: 'CMR-2026-000001' },
    clinicId: 5,
    fields: [
      value('examDate', '2026-01-04'),
      value('provider', 'Sample Clinic'),
      value('physicianName', 'Dr. Example', true),
      value('physicianLicense', null, true),
      value('fitnessOutcome', 'FitToWork'),
      value('restrictionSummary', null),
      value('remarks', null, true),
    ],
    documents: [],
    requirements: [],
  })
}

describe('the address', () => {
  it('names an update, or who a new one is for', () => {
    expect(readUpdateStart(7, '?crew=2')).toEqual({ id: 7 })
    expect(readUpdateStart(null, '?crew=2&type=correct&entry=4')).toEqual({ id: null, crewId: 2, type: 'correct', certificateId: null, entryId: 4, fromId: null })
    expect(readUpdateStart(null, '?crew=x&type=delete&from=0')).toEqual({ id: null, crewId: null, type: null, certificateId: null, entryId: null, fromId: null })
  })
})

describe('request details', () => {
  it('offer the records an update type is for', () => {
    const ids = (type: UpdateType) => recordsFor(type, sampleUpdateOptions()).map((record) => record.id)
    expect(ids('update')).toEqual([11, 12])
    expect(ids('correct')).toEqual([11, 12, 1])
    expect(ids('add')).toEqual([])
  })

  it('need a type, a record, a reason and a date that hasn’t passed', () => {
    expect(wrong(checkChoice({ type: '', record: '' }))).toEqual(['type', 'record'])
    expect(wrong(checkChoice({ type: 'add', record: '' }))).toEqual([])
    expect(wrong(checkRequest(requestForm(null), TODAY))).toEqual(['reasonCode', 'neededBy'])
    expect(wrong(checkRequest({ ...requestForm(sampleUpdate()), neededBy: '2026-12-30' }, TODAY))).toEqual(['neededBy'])
    expect(wrong(checkRequest(requestForm(sampleUpdate()), TODAY))).toEqual([])
  })

  const step = (update: RecordUpdate | null, type: UpdateType | '' = '', open = false) =>
    say(
      <RequestDetailsStep
        options={sampleUpdateOptions(open ? { openRequest: { id: 4, reasonCode: 'other', dueDate: '2027-01-05' } } : {})}
        update={update}
        medicalStatus="fit-to-work"
        choice={{ type, record: '' }}
        form={requestForm(update)}
        errors={{}}
        today={TODAY}
        disabled={false}
        canCreateRecord
        onChoice={nothing}
        onChange={nothing}
      />,
    )

  it('show who it is about and honest wording', () => {
    const said = step(null, 'correct')
    expect(said).toContain('Medical Status Fit to Work')
    expect(said).toContain('No longer in use')
    expect(said).toContain('Examination CMR-2026-000001 · Jan 4, 2026')
    expect(said).toContain('Vaccination / Immunization · no number · no expiry (an update waits for approval)')
    expect(said).toContain('Needed by')
    expect(step(null, 'add')).toContain('For a new examination, create a medical record instead.')
  })

  it('fix the type and record once started, and offer to close an open request', () => {
    expect(step(sampleUpdate())).toContain('Record to be Updated Medical Certificate To change another record, discard this draft first.')
    expect(step(sampleUpdate())).not.toContain('open update request')
    expect(step(sampleUpdate(), '', true)).toContain('This update answers the open update request, due Jan 5, 2027.')
  })
})

describe('the new information', () => {
  const typed = (update: RecordUpdate, changes: Partial<InformationForm>) => ({ ...informationForm(update), ...changes })
  const changed = (update: RecordUpdate, form: InformationForm) => typedFields(update, form, sampleOptions).filter((item) => item.changed).map((item) => item.field)

  it('is compared with the record as it is typed', () => {
    const update = sampleUpdate()
    expect(changed(update, informationForm(update))).toEqual(['number', 'issuedOn', 'expiresOn', 'document'])
    expect(changed(update, typed(update, { number: ' SAMPLE-1 ', remarks: 'Checked' }))).toEqual(['issuedOn', 'expiresOn', 'document', 'remarks'])
  })

  it('has a result only for a type that needs one', () => {
    const update = sampleUpdate({ type: 'add', subject: { kind: 'certificate', id: null, name: null, recordNumber: null }, fields: sampleUpdate().fields.map((item) => ({ ...item, current: null, updated: null, editable: true })) })
    const fields = (certificateType: string) => typedFields(update, typed(update, { certificateType }), sampleOptions).map((item) => item.field)
    expect(fields('DRUG_ALCOHOL_TEST')).toContain('certificateOutcome')
    expect(fields('VACCINATION')).not.toContain('certificateOutcome')
    expect(wrong(checkInformation(update, typed(update, { certificateType: 'DRUG_ALCOHOL_TEST', issuer: 'A', issuedOn: TODAY }), sampleOptions, TODAY))).toEqual(['certificateOutcome'])
  })

  it('asks for restrictions only with that result, and drops them with another', () => {
    const update = exam()
    const restricted = typed(update, { fitnessOutcome: 'FitWithRestrictions' })
    expect(changed(update, restricted)).toEqual(['fitnessOutcome'])
    expect(wrong(checkInformation(update, restricted, sampleOptions, TODAY))).toEqual(['restrictionSummary'])
    expect(typedFields(update, informationForm(update), sampleOptions).map((item) => item.field)).not.toContain('restrictionSummary')
    expect(informationValues(update, typed(update, { restrictionSummary: 'left over' }))).toMatchObject({ clinicId: 5, externalProvider: null, restrictionSummary: null })
    expect(informationValues(update, typed(update, { provider: 'external', externalProvider: ' Other Clinic ' }))).toMatchObject({ clinicId: null, externalProvider: 'Other Clinic' })
  })

  it('leaves a medical request’s own facts alone', () => {
    const update = exam(false)
    expect(changed(update, typed(update, { examDate: '2026-02-02' }))).toEqual([])
    expect(wrong(checkInformation(update, typed(update, { examDate: '' }), sampleOptions, TODAY))).toEqual([])
  })

  it('puts the dates in order, and a withdrawal needs its reason', () => {
    const update = sampleUpdate()
    expect(wrong(checkInformation(update, typed(update, { expiresOn: '2026-01-01' }), sampleOptions, TODAY))).toEqual(['expiresOn'])
    expect(wrong(checkInformation(update, typed(update, { issuedOn: '2027-01-01' }), sampleOptions, TODAY))).toEqual(['issuedOn'])
    const ended = sampleUpdate({ type: 'end-use' })
    expect(wrong(checkInformation(ended, informationForm(ended), sampleOptions, TODAY))).toEqual(['withdrawReason'])
    expect(informationValues(ended, informationForm(ended))).toEqual({ withdrawReason: null, remarks: null })
  })

  it('opens a draft where it stopped', () => {
    expect(firstOpenStep(sampleUpdate({ neededBy: null }), sampleOptions, TODAY)).toBe('request')
    expect(firstOpenStep(exam(), sampleOptions, TODAY)).toBe('information')
    expect(firstOpenStep(sampleUpdate(), sampleOptions, TODAY)).toBe('documents')
  })

  it('stands beside the current record, with only the differences summed up', () => {
    const update = sampleUpdate()
    const html = renderToStaticMarkup(
      <UpdateInformationStep update={update} options={sampleOptions} form={informationForm(update)} errors={{}} today={TODAY} disabled={false} unsaved onChange={nothing} />,
    )
    expect(html).toContain('aria-label="Expiry Date"')
    expect(html).not.toContain('aria-label="Certificate Type"')
    const said = words(html)
    expect(said).toContain('Change Summary (Auto-Compare)')
    expect(said).toMatch(/Expiry Date \(changed\) Jan 5, 2027 Dec 20, 2027/)
    expect(said).toContain('These are the checks of what was last saved.')
  })
})

describe('checks and insights', () => {
  const documents = { rule: 'documents', level: 'fail', messageKey: 'documents.certificate-file', params: {} }
  const update = sampleUpdate({ requirements: [{ code: 'certificate-file', documentTypes: [], uploaded: false }], validation: { ...sampleValidation('fail'), checks: [documents] } })

  it('leave the documents to their own step', () => {
    expect(updateChecks(update, false)).toEqual([])
    expect(updateChecks(update, true).map((check) => check.key)).toEqual(['documents.certificate-file'])
  })

  it('count what is uploaded', () => {
    expect(insights(sampleUpdate()).map((check) => check.key)).toEqual(['uploaded', 'nothing-missing', 'ready'])
    expect(insights(update).map((check) => check.key)).toEqual(['uploaded', 'missing-or-expired', 'not-ready'])
    const step = (shown: RecordUpdate) =>
      say(<AttachDocumentsStep update={shown} options={sampleOptions} service={mockRecordUpdateServices().updates} busy={false} onWork={() => Promise.resolve()} onView={nothing} />)
    expect(step(update)).toContain('0 of 1 documents uploaded')
    expect(step(update)).toContain('The certificate’s file isn’t attached.')
    expect(step(sampleUpdate())).toContain('Documents will be verified by the records officer.')
    expect(step(sampleUpdate({ needsApproval: false }))).not.toContain('records officer')
  })
})

describe('the end', () => {
  const review = (needsApproval: boolean) =>
    say(<ReviewSubmitStep update={sampleUpdate({ needsApproval })} options={sampleOptions} confirmed={false} busy={false} onConfirm={nothing} onStep={nothing} />)
  const complete = (update: RecordUpdate, viewer = 'Robin Example') =>
    say(
      <CompleteStep update={update} options={null} service={mockRecordUpdateServices().updates} viewer={viewer} canSetReview canStart onChanged={nothing} onView={nothing} />,
    )

  it('is announced before it is sent', () => {
    expect(review(true)).toContain('This update goes for approval')
    expect(review(false)).toContain('This update is applied right away')
  })

  it('says who verified the documents, or that nobody did', () => {
    expect(complete(sampleSubmitted('applied'))).toContain('Verified by Sam Sample')
    const direct = complete(sampleSubmitted('applied', { approval: null, verifiedByName: null }))
    expect(direct).toContain('Not separately verified')
    expect(direct).not.toContain('Verified by')
    expect(direct).not.toContain('Approved By')
  })

  it('repeats no row', () => {
    const reported = vi.spyOn(console, 'error').mockImplementation(nothing)
    complete(sampleSubmitted('applied'))
    expect(reported).not.toHaveBeenCalled()
    reported.mockRestore()
  })

  it('shows an applied update whole', () => {
    const said = complete(sampleSubmitted('applied'))
    expect(said).toContain('Medical Record Updated Successfully!')
    expect(said).toContain('Request ID MRU-2026-000123 Updated By Robin Example Approved By Sam Sample')
    expect(said).toContain('Status Completed Record Number CMR-2026-000009')
    expect(said).toContain('Checked against company requirements: Action Required')
    expect(said).toContain('Issue Date Dec 20, 2026 Expiry Date Dec 20, 2027 Next Review Not set')
    expect(said).toContain('Fit to work, with restrictions.')
  })

  it('waits for the approver, who decides on the same page', () => {
    const pending = sampleSubmitted()
    const own = complete(pending)
    expect(own).toContain('Update Submitted for Approval')
    expect(own).toContain('Status Pending Approval')
    expect(own).toContain('Waits for verification')
    expect(own).toContain('Withdraw Update')
    const approver = sampleSubmitted('pending-approval', { canWithdraw: false, approval: { ...pending.approval!, canDecide: true } })
    expect(complete(approver, 'Sam Sample')).toMatch(/Your decision is needed.*Approve Reject/)
    expect(complete({ ...approver, stale: true, validation: null }, 'Sam Sample')).not.toMatch(/ Approve /)
  })

  it('lets only the author start again from a rejected one', () => {
    const rejected = sampleSubmitted('rejected')
    expect(complete(rejected)).toContain('Document unclear. Decided by Sam Sample')
    expect(complete(rejected)).toContain('Start Again from This Update')
    expect(complete(rejected, 'Sam Sample')).not.toContain('Start Again')
  })
})

it('only clinical access prepares updates; the others ask a colleague', () => {
  const rights = (...permissions: string[]) => recordRights(['crew-records.view', ...permissions])
  expect(rights('crew-records.request-update').startUpdate).toBe(false)
  expect(rights('crew-records.request-update', 'crew-records.view-clinical').startUpdate).toBe(true)
  expect(rights('crew-records.edit', 'crew-records.view-clinical').startUpdate).toBe(false)
})

it('the texts claim no OCR, AI, authenticity, clinic verification or legal compliance', () => {
  expect(JSON.stringify(recordActionsEn.update)).not.toMatch(/\bAI\b|\bOCR\b|authentic|genuine|verified by the clinic|MLC|flag state/i)
})
