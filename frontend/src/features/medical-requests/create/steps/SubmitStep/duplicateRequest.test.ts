import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { ApiProblem } from '../../../services/http.ts'
import type { OpenRequests } from '../../../types/medicalRequest.ts'
import { classify } from '../../wizard/useSubmissionData.ts'
import { DuplicateNotice } from './PreSubmitReview.tsx'

// The API client reads the page's address when it loads; these tests run without a browser.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const open: OpenRequests = {
  requests: [
    { id: 77, requestNumber: 'IMC-REQ-2026-000077', status: 'PendingApproval', clinicName: 'HealthFirst', appointmentDate: '2027-01-04', appointmentStartTime: '09:00:00' },
  ],
  hidden: 2,
}

const render = (reasonMissing = false) =>
  renderToStaticMarkup(createElement(DuplicateNotice, { open, reason: '', onReason: () => {}, reasonMissing, disabled: false }))

describe('the duplicate warning', () => {
  it('is an answer of its own, and the next attempt gets a new key', () => {
    const refusal = new ApiProblem('conflict', 409, 'Refused', { conflictCode: 'duplicate-request', duplicates: open })
    expect(classify(refusal)).toEqual({ problem: { kind: 'duplicate', open }, keepKey: false, readiness: null })
  })

  it('links what is open, and only counts what the user can’t open', () => {
    const html = render()
    expect(html).toContain('href="/medical-requests/77"')
    expect(html).toContain('HealthFirst, Jan 4, 2027, 9:00 AM')
    expect(html).toContain('2 open requests you don’t have access to')
    expect(html).not.toContain('Enter a reason')
  })

  it('says when the reason is missing', () => {
    const html = render(true)
    expect(html).toContain('Enter a reason to submit this request.')
    expect(html).toContain('aria-invalid="true"')
  })
})
