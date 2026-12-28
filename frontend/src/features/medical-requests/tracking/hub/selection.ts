import { changeRows, type RowSelection } from '../../../../components/data/rowSelection.ts'
import { MAX_SELECTED, type TrackingItem } from '../types.ts'

/** The rows chosen for export or print, across pages, in the order they were chosen. */
export type Selection = RowSelection<number, TrackingItem>

/** Adds or removes rows. Past the limit the rest are left out and `full` says so. */
export function changeSelection(selection: Selection, rows: readonly TrackingItem[], selected: boolean, max: number = MAX_SELECTED): { selection: Selection; full: boolean } {
  return changeRows(selection, rows, selected, max, (row) => row.id)
}
