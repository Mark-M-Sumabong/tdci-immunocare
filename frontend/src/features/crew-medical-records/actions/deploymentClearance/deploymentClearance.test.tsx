import type { ReactElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { Permission } from '../../../../auth/permissions.ts'
import { SessionContext, type Session } from '../../../../auth/sessionContext.ts'
import { ApiProblem } from '../../../medical-requests/services/http.ts'
import { deploymentClearanceEn } from '../../i18n/clearance.en.ts'
import { recordRights } from '../../hub/recordRights.ts'
import { mockDeploymentClearancesService, sampleChecks, sampleClearance, sampleReadiness, sampleStages, sampleVerification } from '../../services/deploymentClearancesMocks.ts'
import { addMonths, checkStep, clearanceForm, clearanceValues, latestValidUntil, readReplaces, stepOf, withValidFrom } from './clearanceForm.ts'
import { clearanceProblem, statusBadge } from './clearanceText.ts'
import { ClearanceEditor, SavedClearance } from './DeploymentClearanceWizard.tsx'
import { loadClearance } from './loadClearance.ts'
import { watermark } from './previewContent.ts'
import type { Clearance } from './types.ts'
import { VerificationResult } from './verify/ClearanceVerificationPage.tsx'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const nothing = () => undefined
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')
const session = (permissions: string[]): Session => ({ user: { permissions, displayName: 'Robin Example' } }) as unknown as Session
const say = (element: ReactElement) => words(renderToStaticMarkup(<SessionContext.Provider value={session([])}>{element}</SessionContext.Provider>))
/** Left untranslated, or with an unfilled value. */
const BROKEN = /crewMedicalRecords\.|\{\{|undefined|NaN/
const DRAFT = 'DRAFT — not valid until approved'

const service = mockDeploymentClearancesService()
const editor = (options = sampleReadiness(), initial: Clearance | null = null) =>
  say(<ClearanceEditor options={options} initial={initial} reopened={false} replacesId={null} service={service} onChanged={nothing} onReload={nothing} />)
const saved = (clearance: Clearance, changed = false) =>
  say(<SavedClearance clearance={clearance} canCreate changed={changed} service={service} onChanged={nothing} onReload={nothing} />)

/** What the page offers, without the steps' names. */
const buttons = (clearance: Clearance) => saved(clearance).split('Back to Crew Record')[1]

describe('the form', () => {
  const options = sampleReadiness()

  it('starts with the next assignment, for as long as the certificates allow', () => {
    expect(clearanceForm(options, null)).toMatchObject({ deploymentId: '3', vessel: 'MV Sample Horizon', joinDate: '2027-01-15', validFrom: '2026-12-31', validUntil: '2027-08-01', approverId: '6' })
    expect(clearanceForm(sampleReadiness({ deployments: [], approvers: [] }), null)).toMatchObject({ deploymentId: '', vessel: '', approverId: '' })
  })

  it('ends with the first certificate or the longest a clearance may run', () => {
    expect(latestValidUntil(options, '2026-12-31')).toBe('2027-08-01')
    expect(latestValidUntil({ ...options, maxMonths: 3 }, '2026-12-31')).toBe('2027-03-31')
    expect(latestValidUntil({ ...options, readiness: sampleChecks({ certificatesValidUntil: null }) }, '2026-12-31')).toBe('2027-12-31')
    // As the server counts months: the last day where the day doesn't exist.
    expect([addMonths('2026-12-31', 2), addMonths('2027-11-30', 3), addMonths('2026-12-01', 1)]).toEqual(['2027-02-28', '2028-02-29', '2027-01-01'])
  })

  it('moves the last day with the first only while it was the latest', () => {
    const long = { ...options, maxMonths: 3 }
    const form = clearanceForm(long, null)
    expect(withValidFrom(form, '2027-01-15', long).validUntil).toBe('2027-04-15')
    expect(withValidFrom({ ...form, validUntil: '2027-02-01' }, '2027-01-15', long).validUntil).toBe('2027-02-01')
  })

  it('is checked before it is sent', () => {
    const form = clearanceForm(options, null)
    expect(checkStep('readiness', form, options)).toEqual({})
    expect(checkStep('details', form, options)).toEqual({})
    expect(Object.keys(checkStep('readiness', { ...form, vessel: ' ', joinDate: '' }, options))).toEqual(['vessel', 'joinDate'])
    expect(Object.keys(checkStep('readiness', { ...form, endDate: '2027-01-14' }, options))).toEqual(['endDate'])
    expect(checkStep('details', { ...form, validUntil: '2027-08-02' }, options)).toEqual({ validUntil: ['This can’t be later than Aug 1, 2027.'] })
    expect(Object.keys(checkStep('details', { ...form, validFrom: '2026-12-30', approverId: '' }, options))).toEqual(['validFrom', 'approverId'])
    const restricted = sampleReadiness({ readiness: sampleChecks({ withRestrictions: true, reason: 'restrictions' }), restrictions: 'Sample restriction' })
    expect(clearanceForm(restricted, null).restrictions).toBe('Sample restriction')
    expect(Object.keys(checkStep('details', form, restricted))).toEqual(['restrictions'])
    expect([stepOf({ vessel: ['x'] }), stepOf({ validUntil: ['x'] })]).toEqual(['readiness', 'details'])
  })

  it('sends an assignment or what was typed, never both', () => {
    const form = clearanceForm(options, null)
    expect(clearanceValues(form, { version: 4 })).toMatchObject({ version: 4, deploymentId: 3, vessel: null, joinDate: null, approverId: 6, restrictions: null })
    expect(clearanceValues({ ...form, deploymentId: '', vessel: ' MV Other ' }, { replacesId: 9 })).toMatchObject({ replacesId: 9, deploymentId: null, vessel: 'MV Other', joinDate: '2027-01-15' })
    expect([readReplaces('?replaces=9'), readReplaces('?replaces=x'), readReplaces('')]).toEqual([9, null, null])
  })
})

describe('preparing one', () => {
  it('shows the readiness, the deployment and a marked preview', () => {
    const said = editor()
    expect(said).not.toMatch(BROKEN)
    expect(said).toContain('Ready for a deployment clearance')
    expect(said).toContain('Medical Certificate (in order) Valid · expires Aug 1, 2027')
    expect(said).toContain('Deployment Information')
    expect(said).toContain(DRAFT)
    expect(said).toContain('Not approved yet.')
    expect(said).not.toContain('Omar Officer')
  })

  it('stops for someone who isn’t ready, with the reason', () => {
    const checks = sampleChecks({ ready: false, reason: 'certificate-expired' })
    checks.checks[0] = { ...checks.checks[0], status: 'expired' }
    const said = editor(sampleReadiness({ readiness: checks }))
    expect(said).not.toMatch(BROKEN)
    expect(said).toContain('A required certificate has expired.')
    expect(said).toContain('Medical Certificate (not in order) Expired')
    expect(said).not.toMatch(/Deployment Information|Save as Draft|Cleared for deployment/)
  })

  it('leads to the open clearance, but not to a colleague’s draft', () => {
    const open = (status: string) => editor(sampleReadiness({ open: { id: 5, status, mine: false, createdByName: 'Sam Sample' } }))
    expect(open('draft')).toContain('Sam Sample is preparing one (Draft)')
    expect(open('draft')).not.toContain('Open that clearance')
    expect(open('pending-approval')).toContain('Open that clearance')
  })

  it('opens a finished draft on its checks, and one with something missing where it is', () => {
    expect(editor(sampleReadiness(), sampleClearance())).toMatch(/Validation .*Send for Approval/)
    expect(editor(sampleReadiness({ approvers: [] }), sampleClearance())).toContain('There is nobody to choose.')
    expect(editor(sampleReadiness(), sampleClearance({ endDate: '2027-01-01' }))).toContain('Deployment Information')
  })

  it('goes on with the user’s own draft', async () => {
    const mock = mockDeploymentClearancesService()
    const start = { crewId: 1, replacesId: null }
    expect(await loadClearance(start, mock)).toMatchObject({ clearance: null, reopened: false })
    await mock.start(1, clearanceValues(clearanceForm(sampleReadiness(), null)))
    expect(await loadClearance(start, mock)).toMatchObject({ clearance: { status: 'draft' }, reopened: true })
  })
})

describe('a clearance on its way', () => {
  it.each(Object.entries(sampleStages))('%s reads well', (_, stage) => {
    expect(saved(stage())).not.toMatch(BROKEN)
  })

  it('offers the decision to its officer only', () => {
    const pending = sampleStages.pending()
    expect(buttons(pending)).not.toMatch(/ Approve | Reject /)
    const officer = { ...pending, actions: { ...pending.actions, withdraw: false, decide: true } }
    expect(saved(officer)).toMatch(/waits for your decision.* Reject Approve /)
    const stopped = { ...officer, readiness: sampleChecks({ ready: false, reason: 'unfit' }) }
    expect(saved(stopped)).toContain('The latest examination says unfit.')
    expect(buttons(stopped)).toContain(' Reject ')
    expect(buttons(stopped)).not.toMatch(/ Approve /)
  })

  it('is marked as not valid until it is issued, and again once it stops', () => {
    expect(watermark(null)).toBe(DRAFT)
    expect(watermark(sampleStages.pending())).toBe(DRAFT)
    expect(watermark(sampleStages.approved())).toBe('NOT ISSUED YET')
    expect(watermark(sampleStages.issued())).toBeNull()
    for (const validity of ['expired', 'not-valid']) expect(watermark({ ...sampleStages.issued(), validity })).toBe('NOT VALID')
    expect(watermark(sampleStages.revoked())).toBe('NOT VALID')
  })

  it('names the officer as approving only after they did', () => {
    const line = 'Approved electronically by Omar Officer, Company Medical Officer'
    expect(saved(sampleStages.pending())).not.toContain(line)
    expect(saved(sampleStages.issued())).toContain(line)
  })

  it('has its number, code and next actions once issued', () => {
    const said = saved(sampleStages.issued(), true)
    expect(said).toContain('Clearance DCL-2026-000012 is ready.')
    expect(said).toMatch(/SAMP-LE00-CODE-0000.*Revoke.*Create Replacement.*Notify Planning & Deployment.*Download PDF/)
  })

  it('says who can still tell Planning & Deployment', () => {
    const issued = sampleStages.issued()
    expect(saved(issued)).not.toContain('can tell them')
    expect(saved({ ...issued, actions: { ...issued.actions, notify: false } })).toContain('Not yet. Robin Example can tell them.')
  })

  it('says how it ended', () => {
    expect(saved(sampleStages.rejected())).toContain('Reason: Information missing.')
    expect(saved(sampleStages.rejected())).not.toMatch(/Cleared for deployment|, completed/)
    expect(saved(sampleStages.revoked())).toMatch(/By Dina Doctor on .* Reason: Medical status changed\./)
    expect(saved({ ...sampleStages.issued(), validity: 'expired' })).toContain('This clearance has expired')
    expect(statusBadge({ status: 'issued', validity: 'not-valid' })).toEqual({ label: 'Not Valid', tone: 'danger' })
  })

  it('goes from a draft to an issued document only through its officer', async () => {
    const author = mockDeploymentClearancesService()
    const officer = mockDeploymentClearancesService({ as: 'officer' })
    const values = clearanceValues(clearanceForm(sampleReadiness(), null))
    const own = await author.submit(1, (await author.start(1, values)).version)
    await expect(author.issue(1, own.version)).rejects.toMatchObject({ code: 'not-approved' })
    await expect(author.approve(1, own.version, null)).rejects.toMatchObject({ code: 'own-request' })
    const pending = await officer.submit(1, (await officer.start(1, values)).version)
    const approved = await officer.approve(1, pending.version, null)
    expect((await officer.issue(1, approved.version)).status).toBe('issued')
  })
})

describe('a refusal', () => {
  it('has its own words, and offers a reload where that helps', () => {
    const codes = Object.keys(deploymentClearanceEn.problems).filter((code) => !['fields', 'gone', 'failed', 'reload'].includes(code))
    for (const code of codes) {
      expect(clearanceProblem(new ApiProblem('conflict', 409, 'x', { code })).text).not.toMatch(BROKEN)
    }
    expect(clearanceProblem(new ApiProblem('conflict', 409, 'x', { code: 'stale-version' })).kind).toBe('reload')
    expect(clearanceProblem(new ApiProblem('not-found', 404, 'x')).text).toBe(deploymentClearanceEn.problems.gone)
    expect(clearanceProblem(new ApiProblem('validation', 400, 'x', { fieldErrors: { vessel: ['y'] } })).kind).toBe('fields')
  })
})

describe('verification', () => {
  const verified = (changes = {}) => say(<VerificationResult value={sampleVerification(changes)} />)

  it('says how a clearance stands now', () => {
    expect(verified()).toMatch(/This clearance is valid .*Aquino, Ana.*MV Sample Horizon/)
    expect(verified({ validity: 'revoked' })).toContain('This clearance was revoked')
    expect(verified({ validity: 'expired' })).toContain('It was valid until Aug 1, 2027.')
    // Something new from the API is never shown as good.
    expect(verified({ validity: 'paused' })).toContain('not valid any more')
    for (const validity of ['valid', 'not-yet-valid', 'expired', 'revoked', 'not-valid']) expect(verified({ validity })).not.toMatch(BROKEN)
  })

  it('says only that a summary was generated here', () => {
    const said = verified({ kind: 'summary', validity: null, vessel: null, validFrom: null, validUntil: null })
    expect(said).not.toMatch(BROKEN)
    expect(said).toMatch(/This matches a summary generated on Dec 31, 2026/)
    expect(said).not.toMatch(/Valid From|Vessel/)
  })
})

it('claims nothing about authenticity, clinics or the law', () => {
  expect(JSON.stringify(deploymentClearanceEn)).not.toMatch(/authentic|verified by|OCR|\bAI\b|legal|complian|comply|certified/i)
})

it('needs clinical access to prepare or decide, and only its own right to verify', () => {
  const rights = (...permissions: string[]) => recordRights(permissions)
  const { CrewRecordsCreateClearance: create, CrewRecordsApproveClearance: approve, CrewRecordsVerifyClearance: verify, CrewRecordsViewClinical: clinical } = Permission
  expect(rights(create, approve)).toMatchObject({ createClearance: false, approveClearance: false, verifyClearance: false })
  expect(rights(create, approve, clinical)).toMatchObject({ createClearance: true, approveClearance: true })
  expect(rights(verify).verifyClearance).toBe(true)
})
