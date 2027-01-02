/** Server paging with a total count: what the table's footer shows and which pages exist. */
export type PageWindow = {
  /** 1-based number of the first row on the page; 0 when there are no rows. */
  from: number
  /** 1-based number of the last row on the page. */
  to: number
  pageCount: number
}

/** Where to go from an empty page past the end (the total shrank, or an old address): straight to the last page with rows. */
export function lastPageBefore(page: number, pageSize: number, total: number): number {
  return Math.max(1, Math.min(page - 1, pageWindow(1, pageSize, total).pageCount))
}

/** The rows a page covers. A page past the end (the total shrank) covers nothing; the caller can then go back. */
export function pageWindow(page: number, pageSize: number, total: number): PageWindow {
  const size = Math.max(1, Math.floor(pageSize))
  const count = Math.max(0, Math.floor(total))
  const pageCount = Math.max(1, Math.ceil(count / size))
  const current = Math.max(1, Math.floor(page))
  const from = (current - 1) * size + 1
  if (count === 0 || from > count) {
    return { from: 0, to: 0, pageCount }
  }
  return { from, to: Math.min(current * size, count), pageCount }
}
