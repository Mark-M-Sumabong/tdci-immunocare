import { changeRows, type RowSelection } from '../../../../components/data/rowSelection.ts'
import { MAX_BULK, type ApprovalItem } from '../types.ts'

/** The items chosen to decide, across pages. */
export type QueueSelection = RowSelection<string, ApprovalItem>

export const NOTHING_CHOSEN: QueueSelection = new Map()

export function chooseItems(selection: QueueSelection, rows: readonly ApprovalItem[], selected: boolean): { selection: QueueSelection; full: boolean } {
  return changeRows(selection, rows, selected, MAX_BULK, (row) => row.itemKey)
}

/** The row's button, to return the focus to it when its preview closes. */
export function openItemId(itemKey: string): string {
  return `approval-${itemKey}`
}
