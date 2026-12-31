import { describe, expect, it, vi } from 'vitest'
import { ApiProblem } from '../services/http.ts'
import { apiDraftService } from '../services/draftService.ts'
import { discardDraft } from './draftDiscarding.ts'

// The API client reads the page's address when it loads; these tests run without a browser.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const failing = (error: unknown) => ({ discard: () => Promise.reject(error) })

describe('discarding a draft', () => {
  it('is done when the API deleted it, and when it was gone already', async () => {
    expect(await discardDraft({ discard: async () => undefined }, 7)).toEqual({ kind: 'gone' })
    expect(await discardDraft(failing(new ApiProblem('not-found', 404, 'Gone')), 7)).toEqual({ kind: 'gone' })
  })

  it('leads to the submitted request when it was submitted meanwhile', async () => {
    const submitted = new ApiProblem('conflict', 409, 'Submitted', { conflictCode: 'not-a-draft' })
    expect(await discardDraft(failing(submitted), 7)).toEqual({ kind: 'submitted', id: 7 })
  })

  it('says why it failed otherwise', async () => {
    const stale = new ApiProblem('conflict', 409, 'This draft was changed.', { conflictCode: 'stale-version' })
    expect(await discardDraft(failing(stale), 7)).toEqual({ kind: 'failed', message: 'This draft was changed.' })
  })

  it('sends a DELETE and expects no body', async () => {
    const send = vi.fn<typeof fetch>(async () => new Response(null, { status: 204 }))
    vi.stubGlobal('fetch', send)
    await expect(apiDraftService.discard(12)).resolves.toBeUndefined()
    expect(String(send.mock.calls[0][0])).toContain('/api/medical-requests/drafts/12')
    expect(send.mock.calls[0][1]?.method).toBe('DELETE')
  })
})
