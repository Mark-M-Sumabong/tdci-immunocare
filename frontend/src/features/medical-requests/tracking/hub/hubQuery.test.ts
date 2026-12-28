import { describe, expect, it } from 'vitest'
import {
  applyTile,
  crewInitials,
  datesOf,
  defaultTab,
  filtersOf,
  groupOf,
  hasHubFilters,
  HUB_TABS,
  isValidRange,
  localToday,
  readHubQuery,
  resetFilters,
  scopeOf,
  switchTab,
  visibleTabs,
  writeHubQuery,
} from './hubQuery.ts'

const TODAY = '2026-12-26'
const all = [...HUB_TABS]
const read = (search: string) => readHubQuery(search, all, true)

describe('the hub’s tabs', () => {
  it('follow the user’s permissions', () => {
    expect(visibleTabs({ viewTeam: false, viewAll: false, export: false })).toEqual(['my', 'crew', 'clinic'])
    expect(visibleTabs({ viewTeam: true, viewAll: true, export: true })).toEqual(all)
  })

  it('open on the team’s requests, or on the user’s own without that permission', () => {
    expect(defaultTab(all, true)).toBe('team')
    expect(defaultTab(['my', 'crew', 'clinic'], true)).toBe('my')
    expect(readHubQuery('?tab=all', ['my', 'crew', 'clinic'], true).tab).toBe('my')
  })

  it('open on everything for someone in no team who may see it', () => {
    expect(defaultTab(all, false)).toBe('all')
    expect(defaultTab(['my', 'team', 'crew', 'clinic'], false)).toBe('team')
    // The address leaves the start tab out, and an address that names one still opens it.
    expect(writeHubQuery(readHubQuery('', all, false), all, false)).toBe('')
    expect(readHubQuery('?tab=team', all, false).tab).toBe('team')
    expect(writeHubQuery(readHubQuery('?tab=team', all, false), all, false)).toBe('tab=team')
  })

  it('ask for their scope, and never for more than the user can open', () => {
    expect(all.map(scopeOf)).toEqual(['my', 'team', 'all', 'accessible', 'accessible', 'accessible'])
  })

  it('keep the filters on a switch, and close an open group', () => {
    const open = { ...read('?tab=crew&crew=7&status=Completed&page=3'), q: 'cruz' }
    expect(switchTab(open, 'my')).toMatchObject({ tab: 'my', q: 'cruz', status: 'Completed', crewId: null, page: 1 })
    expect(switchTab(read('?tab=clinic&clinic=3'), 'team').clinicId).toBeNull()
    expect(switchTab(read('?clinic=3'), 'clinic').clinicId).toBeNull()
    expect(switchTab(read('?clinic=3'), 'my').clinicId).toBe(3)
  })

  it('group until a group is opened', () => {
    expect(groupOf(read('?tab=crew'))).toBe('crew')
    expect(groupOf(read('?tab=crew&crew=7'))).toBeNull()
    expect(groupOf(read('?tab=clinic'))).toBe('clinic')
    expect(groupOf(read('?tab=clinic&clinic=3'))).toBeNull()
    expect(groupOf(read('?tab=team'))).toBeNull()
  })
})

describe('the hub’s address', () => {
  it('is empty at the defaults and comes back the same otherwise', () => {
    expect(writeHubQuery(read(''), all, true)).toBe('')
    for (const search of [
      'tab=crew&q=ana&service=1&clinic=3&crew=7&status=with-issues&range=90d&sort=crew&page=4',
      'tab=my&range=custom&from=2026-01-01&to=2026-06-30',
      'status=Completed&sort=-appointment',
    ]) {
      expect(writeHubQuery(read(search), all, true)).toBe(search)
    }
  })

  it('drops what it doesn’t know', () => {
    expect(read('?tab=secret&service=abc&clinic=-1&crew=5&status=Draft&range=toString&sort=name&page=0')).toEqual(read(''))
    expect(read('?range=custom&from=2026-02-30&to=2026-03-01').range).toBe('30d')
    expect(read('?range=custom&from=2026-03-02&to=2026-03-01').range).toBe('30d')
    expect(read(`?q=${'x'.repeat(300)}`).q).toHaveLength(100)
  })
})

describe('the hub’s dates', () => {
  it('count today, and are always sent, so the tiles and the table agree', () => {
    expect(datesOf(read(''), TODAY)).toEqual({ from: '2026-11-27', to: TODAY })
    expect(datesOf(read('?range=7d'), TODAY)).toEqual({ from: '2026-12-20', to: TODAY })
    expect(filtersOf(read(''), TODAY)).toMatchObject({ scope: 'team', from: '2026-11-27', to: TODAY, q: undefined, status: undefined })
  })

  it('may be two years apart at most', () => {
    expect(isValidRange('2025-01-01', '2027-01-01')).toBe(true)
    expect(isValidRange('2025-01-01', '2027-01-02')).toBe(false)
    expect(isValidRange('1899-12-31', '1900-01-01')).toBe(false)
    expect(isValidRange('', TODAY)).toBe(false)
  })

  it('are the computer’s own', () => {
    expect(localToday(new Date(2026, 0, 5, 23, 59))).toBe('2026-01-05')
  })
})

describe('the hub’s filters', () => {
  it('don’t send a search that is too short', () => {
    expect(filtersOf(read('?q=a'), TODAY).q).toBeUndefined()
    expect(filtersOf(read('?q=an'), TODAY).q).toBe('an')
  })

  it('give way to a tile, whose number the table then shows', () => {
    const tile = applyTile(read('?tab=crew&crew=7&q=ana&service=1&clinic=3&range=90d&page=2'), 'with-issues')
    expect(tile).toMatchObject({ tab: 'crew', status: 'with-issues', q: '', serviceType: null, clinicId: null, crewId: null, range: '90d', page: 1 })
  })

  it('reset to the tab’s first list', () => {
    const used = read('?tab=my&q=ana&range=custom&from=2026-01-01&to=2026-02-01&sort=crew')
    expect(hasHubFilters(used)).toBe(true)
    expect(resetFilters(used)).toEqual(read('?tab=my'))
    expect(hasHubFilters(resetFilters(used))).toBe(false)
  })
})

describe('crewInitials', () => {
  it('puts the given name first', () => {
    expect(crewInitials('Dela Cruz, Maria')).toBe('MD')
    expect(crewInitials('Cher')).toBe('C')
    expect(crewInitials('')).toBe('')
  })
})
