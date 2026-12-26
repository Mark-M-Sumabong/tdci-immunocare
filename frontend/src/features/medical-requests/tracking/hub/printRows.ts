import type { TrackingListService } from '../services/requestList.ts'
import { TRACKING_MAX_PAGE_SIZE, type TrackingFilters, type TrackingItem } from '../types.ts'

/** A printed list stops here; a longer one is what the export is for. */
export const MAX_PRINTED = 200

/** The filtered list's first rows, for paper, read page by page in the table's order. */
export async function loadPrintRows(service: TrackingListService, filters: TrackingFilters, sort: string): Promise<{ rows: TrackingItem[]; total: number }> {
  const rows: TrackingItem[] = []
  const seen = new Set<number>()
  let total = 0
  for (let page = 1; page <= MAX_PRINTED / TRACKING_MAX_PAGE_SIZE; page += 1) {
    const list = await service.list({ ...filters, sort, page, pageSize: TRACKING_MAX_PAGE_SIZE })
    total = list.total
    // A request submitted meanwhile moves the others down a place, so one can come twice.
    rows.push(...list.items.filter((item) => !seen.has(item.id)))
    list.items.forEach((item) => seen.add(item.id))
    if (page * TRACKING_MAX_PAGE_SIZE >= total) {
      break
    }
  }
  return { rows, total }
}
