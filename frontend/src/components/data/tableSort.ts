/** A server sort as the API takes it: a key, with `-` first for descending. */
export type SortDirection = 'ascending' | 'descending' | 'none'

/** How a list sorted by `sort` is ordered by `key`. */
export function directionOf(sort: string, key: string): SortDirection {
  return sort === key ? 'ascending' : sort === `-${key}` ? 'descending' : 'none'
}

/** The sort after clicking a column's header: ascending first, then the other way round. */
export function nextSort(sort: string, key: string): string {
  return directionOf(sort, key) === 'ascending' ? `-${key}` : key
}
