import { describe, expect, it, vi } from 'vitest'
import { hasText } from '../../../../i18n/i18n.ts'
import { REQUEST_ACTION_ORDER } from '../../types/requestDetail.ts'
import { mockTrackingServices, sampleRequests } from '../services/trackingMocks.ts'
import { SEARCH_BY, type TrackingFlowStep } from '../types.ts'
import { activityRows, relationLabel, resultsText, shortcutLabel, statusDescription, stepOutcome, trackingSteps } from './flowText.ts'
import {
  EMPTY_SEARCH,
  outcomeOf,
  QUICK_TRACK_PRESETS,
  readSearch,
  searchParameters,
  searchProblem,
  writeSearch,
  type SearchForm,
} from './step1-search/searchQuery.ts'

// The API client reads the page's address when it loads; these tests run without a browser.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const form = (patch: Partial<SearchForm>): SearchForm => ({ ...EMPTY_SEARCH, ...patch })
const services = mockTrackingServices()
const texts = (group: string, keys: readonly string[]) => keys.filter((key) => !hasText(`medicalRequests.tracking.track.${group}.${key}`))

describe('step 1’s form', () => {
  it('needs something to search for, or a filter', () => {
    expect(searchProblem(EMPTY_SEARCH)).toEqual({ field: 'value', key: 'nothing' })
    expect(searchProblem(form({ value: '   ' }))).toEqual({ field: 'value', key: 'nothing' })
    expect(searchProblem(form({ value: ' 5 ', mine: true }))).toEqual({ field: 'value', key: 'tooShort' })
    expect(searchProblem(form({ value: '35' }))).toBeNull()
    for (const filter of [{ crew: { id: 1, name: '', code: '' } }, { serviceType: 1 }, { clinicId: 1 }, { status: 'closed' }, { from: '2026-12-01' }, { mine: true }] as const) {
      expect(searchProblem(form(filter))).toBeNull()
    }
  })

  it('takes dates in order only', () => {
    expect(searchProblem(form({ from: '2026-12-02', to: '2026-12-01' }))).toEqual({ field: 'dates', key: 'dates' })
    expect(searchProblem(form({ from: '2026-12-01', to: '2026-12-01' }))).toBeNull()
    expect(searchProblem(form({ to: '0202-12-01' }))).toEqual({ field: 'dates', key: 'dates' })
  })

  it('sends Search By only with a value', () => {
    expect(searchParameters(form({ by: 'crewName', mine: true }), 1)).not.toHaveProperty('by')
    expect(searchParameters(form({ by: 'crewName', value: ' ana ', crew: { id: 9, name: 'x', code: 'y' } }), 2)).toMatchObject({ by: 'crewName', value: 'ana', crewId: 9, page: 2 })
  })
})

describe('step 1’s address', () => {
  it('keeps the whole search, so Track Another Request finds it again', () => {
    const asked = {
      kind: 'search',
      page: 3,
      form: form({
        by: 'clinicRef',
        value: 'A&B 1',
        crew: { id: 9, name: '', code: '' },
        serviceType: 2,
        clinicId: 3,
        status: 'with-issues',
        from: '2026-12-01',
        to: '2026-12-09',
        mine: true,
      }),
    } as const
    expect(readSearch(`?${writeSearch(asked)}`)).toEqual({ form: asked.form, asked })
  })

  it('keeps a preset and its page', () => {
    const asked = { kind: 'preset', preset: 'for-clearance', page: 2 } as const
    expect(writeSearch(asked)).toBe('preset=for-clearance&page=2')
    expect(readSearch('?preset=for-clearance&page=2').asked).toEqual(asked)
  })

  it('asks nothing for an empty or impossible address', () => {
    expect(writeSearch(null)).toBe('')
    for (const address of ['', '?by=crewId', '?by=crewId&value=x', '?preset=other', '?status=Draft', '?from=2026-12-09&to=2026-12-01', '?crew=abc']) {
      expect(readSearch(address).asked).toBeNull()
    }
    expect(readSearch('?by=passport&value=1935').form.by).toBe('requestId')
  })
})

describe('what was found', () => {
  const search = async (patch: Partial<SearchForm>) => outcomeOf(await services.search.search(searchParameters(form(patch), 1)))

  it('is one request, several to choose from, or nothing, by every search type', async () => {
    expect(await search({ by: 'requestId', value: '000008' })).toMatchObject({ kind: 'match', request: { id: 8 } })
    expect(await search({ by: 'crewId', value: 'CRW-00103' })).toMatchObject({ kind: 'match', request: { id: 7 } })
    expect(await search({ by: 'crewName', value: 'ana' })).toMatchObject({ kind: 'list', list: { total: 2 } })
    expect(await search({ by: 'clinicRef', value: 'REF-5' })).toMatchObject({ kind: 'match', request: { id: 5 } })
    expect(await search({ by: 'requestId', value: '999999' })).toEqual({ kind: 'none' })
  })

  it('is always a list for a preset, with as many rows as it counts', async () => {
    const { presets } = await services.quickTrack.get()
    for (const { key, count } of presets) {
      const outcome = outcomeOf(await services.requests.list({ scope: 'accessible', preset: key }))
      expect(outcome).toMatchObject(count === 0 ? { kind: 'none' } : { kind: 'list', list: { total: count } })
    }
  })
})

describe('step 2', () => {
  const step = (patch: Partial<TrackingFlowStep>): TrackingFlowStep => ({ key: 'x', name: 'X', status: 'Pending', at: null, since: null, plannedOn: null, ...patch })

  it('marks one current step, and never shows a plan as something that happened', async () => {
    const steps = trackingSteps(await services.tracking.get(6))
    expect(steps.map((s) => s.state)).toEqual(['completed', 'completed', 'completed', 'current', 'upcoming', 'upcoming'])
    expect(steps[0].detail).not.toMatch(/Planned/)
    expect(steps[3].detail).toMatch(/^Since .* · Planned /)
    expect(steps[4].detail).toMatch(/^Planned /)
    expect(trackingSteps(await services.tracking.get(4))[2].state).toBe('stopped')
  })

  it('falls back to the page frame’s steps when the process couldn’t be read', async () => {
    const view = await services.tracking.get(6)
    expect(trackingSteps({ ...view, steps: null }).map((s) => s.state)).toEqual(trackingSteps(view).map((s) => s.state))
  })

  it('says how each step stands', () => {
    expect(stepOutcome(step({}))).toBe('Pending')
    expect(stepOutcome(step({ status: 'InProgress', since: '2026-12-01T00:00:00Z' }))).toBe('In progress')
    expect(stepOutcome(step({ status: 'Skipped' }))).toBe('Skipped')
    expect(stepOutcome(step({ status: 'Completed' }))).toBe('Completed')
    expect(stepOutcome(step({ status: 'Completed', at: '2026-12-01T00:00:00Z' }))).toMatch(/2026/)
  })

  it('shows audit rows, or what happened for people without the audit trail', () => {
    const [row] = activityRows({
      events: null,
      hasMore: false,
      steps: [
        {
          kind: 'step',
          key: 'approved',
          number: 2,
          name: 'Medical Approval',
          status: 'Completed',
          owner: { kind: 'person', person: 'Ana Reyes', role: 'Medical Officer' },
          at: '2026-12-01T00:00:00Z',
          remark: { text: 'Reviewed' },
        },
      ],
    })
    expect(row).toMatchObject({ action: 'Medical Approval: Completed', by: 'Ana Reyes', remarks: 'Reviewed' })
    const [event] = activityRows({
      steps: null,
      hasMore: false,
      events: [
        {
          id: 1,
          occurredAt: '2026-12-01T00:00:00Z',
          category: 'Results',
          actionCode: 'results.recorded',
          labelKey: 'results.recorded',
          detailKey: 'results.recorded.generic',
          params: { medicalResult: 'Unfit' },
          performedBy: { kind: 'System', name: null, roles: [] },
          channel: 'Web',
          onBehalfOf: null,
          backfilled: false,
        },
      ],
    })
    expect(event.remarks).not.toMatch(/unfit/i)
    expect(event.by).toBe('System')
  })

  it('has a text for everything the API can send, and hides an action it doesn’t know', () => {
    expect(texts('search.byOptions', SEARCH_BY)).toEqual([])
    expect(texts('search.placeholder', SEARCH_BY)).toEqual([])
    expect(texts('quickTrack.presets', QUICK_TRACK_PRESETS)).toEqual([])
    expect(texts('quickTrack.hints', QUICK_TRACK_PRESETS)).toEqual([])
    const statuses = ['pending-approval', 'approved', 'scheduled', 'in-progress', 'for-review', 'completed', 'rejected', 'cancelled']
    expect(statuses.filter((key) => statusDescription(key) === null)).toEqual([])
    expect(statusDescription('newer')).toBeNull()
    expect([...REQUEST_ACTION_ORDER, 'assign', 'remind-crew', 'link', 'add-note'].filter((code) => shortcutLabel(code) === null)).toEqual([])
    expect(shortcutLabel('newer')).toBeNull()
    expect(relationLabel('replaced-by')).toBe('Replaced by')
    expect(relationLabel('newer')).toBe('newer')
  })

  it('says whether there are results, never which', () => {
    expect(resultsText({ status: 'pending', releasedAt: null })).toBe('Not recorded yet')
    expect(resultsText({ status: 'released', releasedAt: '2026-12-01T00:00:00Z' })).toMatch(/^Released .*2026/)
    expect(resultsText({ status: 'none', releasedAt: null })).toBe('This request has no recorded results')
  })

  it('answers a request that isn’t the user’s like one that doesn’t exist', async () => {
    expect(sampleRequests.some((r) => r.id === 99)).toBe(false)
    await expect(services.tracking.get(99)).rejects.toMatchObject({ kind: 'not-found' })
  })
})
