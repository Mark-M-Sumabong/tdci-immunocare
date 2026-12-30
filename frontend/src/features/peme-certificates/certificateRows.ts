import type { CertificateRow } from './types.ts'

export type KeyedRow = CertificateRow & { key: string }

/** One crew member can have several rows, even two of one type with one expiry date, so each gets a key of its own. */
export function keyedRows(rows: readonly CertificateRow[]): KeyedRow[] {
  const seen = new Map<string, number>()
  return rows.map((row) => {
    const base = `${row.crew.crewId}-${row.certificate.type}-${row.certificate.expiresOn ?? ''}`
    const count = seen.get(base) ?? 0
    seen.set(base, count + 1)
    return { ...row, key: count === 0 ? base : `${base}-${count}` }
  })
}

/** The row's button, to return the focus to it when its panel closes. */
export const openRowId = (key: string) => `certificate-${key}`
