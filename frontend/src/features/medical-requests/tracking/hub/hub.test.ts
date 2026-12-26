import { describe, expect, it, vi } from 'vitest'
import { hasText } from '../../../../i18n/i18n.ts'
import { filterParameters } from '../services/requestList.ts'
import { mockTrackingServices, sampleRequests } from '../services/trackingMocks.ts'
import type { TrackingItem } from '../types.ts'
import { HUB_RANGES, HUB_STATUSES, HUB_STATUS_GROUPS, HUB_TABS } from './hubQuery.ts'
import { appointmentText, hubStatusLabel, issueLabel, totalTrend, turnaroundText } from './hubText.ts'
import { loadPrintRows, MAX_PRINTED } from './printRows.ts'
import { changeSelection } from './selection.ts'

// The API client reads the page's address when it loads; these tests run without a browser.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const FILTERS = { scope: 'all', from: '2026-11-27', to: '2026-12-26' } as const
const row = (id: number): TrackingItem => ({ ...sampleRequests[0], id })

describe('the selection', () => {
  it('adds and removes rows, and stops at the limit', () => {
    const two = changeSelection(new Map(), [row(1), row(2)], true, 3)
    expect([[...two.selection.keys()], two.full]).toEqual([[1, 2], false])
    const more = changeSelection(two.selection, [row(2), row(3), row(4)], true, 3)
    expect([[...more.selection.keys()], more.full]).toEqual([[1, 2, 3], true])
    expect([...changeSelection(more.selection, [row(1), row(9)], false, 3).selection.keys()]).toEqual([2, 3])
    expect(two.selection.size).toBe(2)
  })
})

describe('the printed list', () => {
  const service = (total: number) => {
    const pages: number[] = []
    return {
      pages,
      service: {
        ...mockTrackingServices().requests,
        list: async ({ page = 1, pageSize = 10 }) => {
          pages.push(page)
          const count = Math.max(0, Math.min(pageSize, total - (page - 1) * pageSize))
          return { items: Array.from({ length: count }, (_, index) => row((page - 1) * pageSize + index + 1)), groups: null, total, page, pageSize }
        },
      },
    }
  }

  it('reads as many pages as there are, up to its limit', async () => {
    const short = service(60)
    expect((await loadPrintRows(short.service, FILTERS, 'crew')).rows).toHaveLength(60)
    expect(short.pages).toEqual([1, 2])
    const long = service(1000)
    const printed = await loadPrintRows(long.service, FILTERS, 'crew')
    expect([printed.rows.length, printed.total, long.pages.length]).toEqual([MAX_PRINTED, 1000, 4])
    expect((await loadPrintRows(service(0).service, FILTERS, 'crew')).rows).toEqual([])
  })

  it('shows a request once when the list moved between two pages', async () => {
    const base = service(60).service
    const moved = {
      ...base,
      list: async (query: Parameters<typeof base.list>[0]) => {
        const list = await base.list(query)
        return query.page === 2 ? { ...list, items: [row(50), ...list.items] } : list
      },
    }
    const ids = (await loadPrintRows(moved, FILTERS, 'crew')).rows.map((r) => r.id)
    expect(new Set(ids).size).toBe(ids.length)
  })
})

describe('the hub’s texts', () => {
  it('exist for every tab, range, status and issue', () => {
    const keys = [...HUB_TABS.map((tab) => `tabs.${tab}`), ...Object.keys(HUB_RANGES).map((range) => `filters.ranges.${range}`)]
    for (const key of keys) {
      expect(hasText(`medicalRequests.tracking.hub.${key}`), key).toBe(true)
    }
    for (const status of [...HUB_STATUS_GROUPS, ...HUB_STATUSES]) {
      expect(hubStatusLabel(status), status).not.toContain('medicalRequests')
    }
    for (const code of ['sla-breached', 'sla-at-risk', 'escalation-open', 'document-rejected', 'document-missing', 'approval-overdue', 'appointment-passed']) {
      expect(issueLabel(code), code).not.toBe(code)
    }
    expect(issueLabel('new-code')).toBe('new-code')
  })

  it('call a completed request completed, not fit to work', () => {
    expect(hubStatusLabel('Completed')).toBe('Completed')
  })

  it('show the change, or none without an earlier period', () => {
    expect(totalTrend({ count: 9, previous: 8, changePercent: 12.5 })).toMatchObject({ direction: 'up', text: '12.5% vs. previous period' })
    expect(totalTrend({ count: 6, previous: 8, changePercent: -25 })?.direction).toBe('down')
    expect(totalTrend({ count: 8, previous: 8, changePercent: 0 })?.direction).toBe('flat')
    expect(totalTrend({ count: 8, previous: 0, changePercent: null })).toBeNull()
  })

  it('show the turnaround in days, or a dash', () => {
    expect(turnaroundText({ averageDays: 1, sample: 2 })).toMatch(/^1(\.0)? day$/)
    expect(turnaroundText({ averageDays: 3.2, sample: 2 })).toBe('3.2 days')
    expect(turnaroundText({ averageDays: null, sample: 0 })).toBe('—')
  })

  it('show an appointment with or without its time', () => {
    expect(appointmentText(null)).toBeNull()
    expect(appointmentText({ id: 1, name: 'A', appointmentDate: null, appointmentTime: null })).toBeNull()
    expect(appointmentText({ id: 1, name: 'A', appointmentDate: '2027-01-05', appointmentTime: null })).toContain('2027')
    expect(appointmentText({ id: 1, name: 'A', appointmentDate: '2027-01-05', appointmentTime: '09:30:00' })).toContain('9:30')
  })
})

describe('the hub’s services', () => {
  it('send the same filters for the list and the export', () => {
    expect(filterParameters({ ...FILTERS, q: ' ana ', clinicId: 3, status: 'closed' })).toMatchObject({ scope: 'all', q: 'ana', clinicId: 3, status: 'closed' })
  })

  it('are imitated with tiles that agree with their lists', async () => {
    const { requests, dashboard } = mockTrackingServices()
    const tiles = await dashboard.get(FILTERS.scope, FILTERS.from, FILTERS.to)
    const count = async (status?: string) => (await requests.list({ ...FILTERS, status })).total
    expect([tiles.total.count, tiles.inProgress, tiles.completed, tiles.scheduled, tiles.withIssues, tiles.closed]).toEqual([
      await count(),
      await count('in-progress'),
      await count('Completed'),
      await count('Scheduled'),
      await count('with-issues'),
      await count('closed'),
    ])
    expect(tiles.total.count).toBe(tiles.inProgress + tiles.completed + tiles.scheduled + tiles.closed)
  })
})
