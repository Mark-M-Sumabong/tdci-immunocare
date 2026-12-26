/** A place in the row of page numbers: a page, or a gap where pages were left out. */
export type PageSlot = number | 'gap'

/**
 * The page numbers to offer: the first, the last, and the current one with its neighbours, at most seven places. A gap
 * always stands for at least two pages; a single left-out page is shown instead.
 */
export function pageNumbers(page: number, pageCount: number): PageSlot[] {
  const last = Math.max(1, Math.floor(pageCount))
  const current = Math.min(Math.max(1, Math.floor(page)), last)
  if (last <= 7) {
    return Array.from({ length: last }, (_, index) => index + 1)
  }
  if (current <= 4) {
    return [1, 2, 3, 4, 5, 'gap', last]
  }
  if (current >= last - 3) {
    return [1, 'gap', last - 4, last - 3, last - 2, last - 1, last]
  }
  return [1, 'gap', current - 1, current, current + 1, 'gap', last]
}
