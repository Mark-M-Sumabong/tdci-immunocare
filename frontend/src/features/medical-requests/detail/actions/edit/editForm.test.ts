import { describe, expect, it } from 'vitest'
import type { ChangeRequest, EditField, EditPreview } from '../types.ts'
import {
  changedFields,
  fieldText,
  initialForm,
  isMaterial,
  payloadOf,
  previewChanges,
  rebase,
  sameForm,
  validateForm,
  valuesOf,
  type EditFormState,
  type EditValues,
} from './editForm.ts'

const field = (name: string, value: string | null, rule: EditField['rule'] = 'Minor', label?: string): EditField => ({
  field: name,
  rule,
  lock: rule === 'Locked' ? 'Reschedule' : null,
  before: { value, label },
  after: null,
  problem: null,
})

/** An approved request: coverage is material, the rest minor. */
const fields: EditField[] = [
  field('priority', 'Standard'),
  field('requestingUnitId', '4', 'Minor', 'Crewing'),
  field('deploymentId', '11', 'Minor', 'MV Aurora'),
  field('remarks', 'Call first'),
  field('coverageType', 'PartiallyCovered', 'Material'),
  field('companySharePercent', '60', 'Material'),
  field('clinicId', '3', 'Locked', 'HealthFirst'),
]

const preview = { fields, version: 7 } as EditPreview
const form = (values: Partial<EditValues> = {}, more: Partial<EditFormState> = {}): EditFormState => ({
  values: { ...valuesOf(fields), ...values },
  reasonCode: '',
  reasonText: '',
  ...more,
})

describe('what changed', () => {
  it('sends only the changed fields, never a locked one', () => {
    expect(payloadOf(form().values, fields)).toEqual({})
    expect(payloadOf(form({ priority: 'Urgent', requestingUnitId: '6' }).values, fields)).toEqual({ priority: 'Urgent', requestingUnitId: 6 })
  })

  it('clears the vessel and the remarks with null', () => {
    expect(payloadOf(form({ deploymentId: '', remarks: '  ' }).values, fields)).toEqual({ deploymentId: null, remarks: null })
  })

  it('ignores spaces around the remarks, and a share that no longer applies', () => {
    expect(changedFields(form({ remarks: ' Call first ' }).values, fields)).toEqual([])
    expect(payloadOf(form({ coverageType: 'SelfPay' }).values, fields)).toEqual({ coverageType: 'SelfPay' })
  })

  it('needs approval only when a material field changes', () => {
    expect(isMaterial(changedFields(form({ priority: 'Urgent' }).values, fields), fields)).toBe(false)
    expect(isMaterial(changedFields(form({ priority: 'Urgent', companySharePercent: '70' }).values, fields), fields)).toBe(true)
  })
})

describe('the justification', () => {
  it('is required for a material change and for Other, but never for a draft', () => {
    const material = form({ companySharePercent: '70' })
    expect(validateForm(material, fields).reasonText).toBeDefined()
    expect(validateForm(material, fields, true)).toEqual({})
    expect(validateForm({ ...material, reasonText: 'New contract' }, fields)).toEqual({})
    expect(validateForm(form({ priority: 'Urgent' }), fields)).toEqual({})
    expect(validateForm(form({ priority: 'Urgent' }, { reasonCode: 'other' }), fields).reasonText).toBeDefined()
    expect(validateForm(form({}, { reasonText: 'x'.repeat(501) }), fields).reasonText).toBeDefined()
  })
})

describe('the company share', () => {
  it('must be a whole number from 1 to 99 when partially covered', () => {
    for (const share of ['', '0', '100', '12.5', 'abc']) {
      expect(validateForm(form({ companySharePercent: share }, { reasonText: 'Why' }), fields).companySharePercent).toBeDefined()
    }
    expect(validateForm(form({ coverageType: 'SelfPay', companySharePercent: '' }, { reasonText: 'Why' }), fields)).toEqual({})
  })
})

describe('drafts and reloads', () => {
  const draft = {
    changes: [{ field: 'priority', before: null, after: { value: 'Critical' } }],
    reasonCode: 'operational',
    reasonText: null,
  } as unknown as ChangeRequest

  it('starts from the request with the draft over it', () => {
    expect(initialForm(preview, draft)).toEqual(form({ priority: 'Critical' }, { reasonCode: 'operational' }))
    expect(initialForm(preview, null)).toEqual(form())
  })

  it('keeps what was typed when the request loads again, and takes the rest from the server', () => {
    const typed = form({ remarks: 'Call after lunch' }, { reasonText: 'Why' })
    const latest = form({ priority: 'Urgent' })
    expect(rebase(typed, form(), latest)).toEqual(form({ priority: 'Urgent', remarks: 'Call after lunch' }, { reasonText: 'Why' }))
  })

  it('is unsaved only when something would be saved differently', () => {
    expect(sameForm(form({ remarks: 'Call first ' }), form())).toBe(true)
    expect(sameForm(form({}, { reasonText: 'Why' }), form())).toBe(false)
  })
})

describe('the before-and-after table', () => {
  it('names values for people', () => {
    expect(fieldText('requestingUnitId', { value: '4', label: 'Crewing' })).toBe('Crewing')
    expect(fieldText('companySharePercent', { value: '60' })).toBe('60%')
    expect(fieldText('appointmentDate', { value: '2027-01-12' })).toBe('Jan 12, 2027')
    expect(fieldText('priority', { value: 'Urgent' })).toBe('Urgent')
    expect(fieldText('remarks', { value: null })).toBeNull()
  })

  it('lists only the fields that change', () => {
    const changed = [{ ...fields[0], after: { value: 'Urgent' } }, fields[1]]
    expect(previewChanges(changed).map((change) => change.field)).toEqual(['priority'])
  })
})
