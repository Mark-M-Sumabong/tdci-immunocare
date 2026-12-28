/** Rows chosen in a list, across its pages, in the order they were chosen. */
export type RowSelection<Key, Row> = ReadonlyMap<Key, Row>

/** Adds or removes rows. Past the limit the rest are left out and `full` says so. */
export function changeRows<Key, Row>(
  selection: RowSelection<Key, Row>,
  rows: readonly Row[],
  selected: boolean,
  max: number,
  keyOf: (row: Row) => Key,
): { selection: RowSelection<Key, Row>; full: boolean } {
  const next = new Map(selection)
  let full = false
  for (const row of rows) {
    const key = keyOf(row)
    if (!selected) {
      next.delete(key)
    } else if (next.has(key) || next.size < max) {
      next.set(key, row)
    } else {
      full = true
    }
  }
  return { selection: next, full }
}
