import { describe, expect, it, vi } from 'vitest'
import { canOpen } from '../../../layouts/navigation.ts'
import { Permission } from '../../../auth/permissions.ts'
import { listAddress, rememberListAddress } from '../../../routes/listReturn.ts'
import { decidedPath, readShown, waitingPath } from './approvalChanges.ts'

// The API client reads the page's address when it loads; these tests run without a browser.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

describe('changes waiting for approval', () => {
  it('open on the page where they are decided, and lead back to the list', () => {
    expect(waitingPath({ requestId: 7, kind: 'Edit' })).toBe('/medical-requests/7/edit?from=changes')
    expect(waitingPath({ requestId: 7, kind: 'Escalation' })).toBe('/medical-requests/7/escalate?from=changes')
    expect(waitingPath({ requestId: 7, kind: 'Reopen' })).toBe('/medical-requests/7/cancel?from=changes')
  })

  it('open a decided edit or reschedule on the request, not on an empty form', () => {
    expect(decidedPath({ requestId: 7, kind: 'Reschedule' })).toBe('/medical-requests/7?from=changes')
    expect(decidedPath({ requestId: 7, kind: 'Edit' })).toBe('/medical-requests/7?from=changes')
    expect(decidedPath({ requestId: 7, kind: 'Cancellation' })).toBe('/medical-requests/7/cancel?from=changes')
  })

  it('shows what is waiting unless the address asks for the decisions', () => {
    expect([readShown(''), readShown('?show=decided'), readShown('?show=other')]).toEqual(['pending', 'decided', 'pending'])
  })

  it('returns to the view as it was left, apart from the other view', () => {
    rememberListAddress('changes', 'show=decided')
    expect(listAddress('changes')).toBe('/medical-requests/approvals/changes?show=decided')
    expect(listAddress('approvals')).toBe('/medical-requests/approvals')
  })
})

describe('the Approvals menu item (X-11)', () => {
  it('is there for whoever can view requests, not only for approvers of new ones', () => {
    expect(canOpen([Permission.MedicalRequestsView], 'medical-requests/approvals')).toBe(true)
    expect(canOpen([Permission.DashboardView], 'medical-requests/approvals')).toBe(false)
  })
})
