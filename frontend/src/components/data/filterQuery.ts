/** A filter bar's values, as kept in the address: `?category=&from=&to=&q=&page=`. Empty strings are "no filter". */
export type FilterQuery = {
  category: string
  /** First day, `YYYY-MM-DD`. */
  from: string
  /** Last day, included, `YYYY-MM-DD`. */
  to: string
  search: string
  page: number
}

export const EMPTY_FILTER_QUERY: FilterQuery = { category: '', from: '', to: '', search: '', page: 1 }

/** The address keys; anything else in the query belongs to someone else and is kept. */
export const FILTER_QUERY_KEYS = ['category', 'from', 'to', 'q', 'page'] as const

const DAY = /^(\d{4})-(\d{2})-(\d{2})$/

/** A category name as the API writes them, for when the allowed list isn't known yet. */
const CATEGORY = /^[A-Za-z][A-Za-z-]{0,39}$/

/** A real calendar day written as `YYYY-MM-DD` (no 2026-02-31). */
export function isDay(value: string): boolean {
  const match = DAY.exec(value)
  if (!match) return false
  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])]
  const date = new Date(Date.UTC(year, month - 1, day))
  return date.getUTCFullYear() === year && date.getUTCMonth() === month - 1 && date.getUTCDate() === day
}

/**
 * Reads the filters from a query string. A category not in `categories` (or, without the list, not shaped like a
 * category name), a malformed day or page are dropped, and an end before the start is dropped too, so a hand-edited
 * or stale link still opens a valid view. Without the list, the server refuses a category the viewer can't use.
 */
export function readFilterQuery(query: string, categories?: readonly string[]): FilterQuery {
  const params = new URLSearchParams(query)
  const category = params.get('category') ?? ''
  const from = params.get('from') ?? ''
  const to = params.get('to') ?? ''
  const page = Number(params.get('page'))
  const validFrom = isDay(from) ? from : ''
  const validTo = isDay(to) && !(validFrom && to < validFrom) ? to : ''
  return {
    category: (categories ? categories.includes(category) : CATEGORY.test(category)) ? category : '',
    from: validFrom,
    to: validTo,
    search: (params.get('q') ?? '').trim(),
    page: Number.isInteger(page) && page > 1 ? page : 1,
  }
}

/** The query string with these filters, keeping any other parameters as they were. No leading `?`. */
export function writeFilterQuery(filters: FilterQuery, query: string): string {
  const params = new URLSearchParams(query)
  for (const key of FILTER_QUERY_KEYS) params.delete(key)
  if (filters.category) params.set('category', filters.category)
  if (filters.from) params.set('from', filters.from)
  if (filters.to) params.set('to', filters.to)
  if (filters.search.trim()) params.set('q', filters.search.trim())
  if (filters.page > 1) params.set('page', String(filters.page))
  return params.toString()
}

/** Whether any filter narrows the list (the page doesn't count). */
export function hasFilters(filters: FilterQuery): boolean {
  return Boolean(filters.category || filters.from || filters.to || filters.search.trim())
}
