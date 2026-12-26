import { MAX_SELECTED, type TrackingItem } from '../types.ts'

/** The rows chosen for export or print, across pages, in the order they were chosen. */
export type Selection = ReadonlyMap<number, TrackingItem>

/** Adds or removes rows. Past the limit the rest are left out and `full` says so. */
export function changeSelection(selection: Selection, rows: readonly TrackingItem[], selected: boolean, max: number = MAX_SELECTED): { selection: Selection; full: boolean } {
  const next = new Map(selection)
  let full = false
  for (const row of rows) {
    if (!selected) {
      next.delete(row.id)
    } else if (next.has(row.id) || next.size < max) {
      next.set(row.id, row)
    } else {
      full = true
    }
  }
  return { selection: next, full }
}
