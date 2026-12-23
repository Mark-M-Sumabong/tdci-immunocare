/** The latest check of a hash-chained log, as the server sends it (`GET /api/audit/integrity`). */
export type IntegrityCheck = {
  outcome: string
  checkedAt: string
  recordsChecked: number
  headSeq: number
  failedSeq?: number | null
  failureKind?: string | null
}

export type IntegrityData = {
  enabled: boolean
  latest?: IntegrityCheck | null
  newerRecords: number
}

/** What the card says. Only a stored passing check is ever "verified". */
export type IntegrityState =
  | { kind: 'not-enabled' }
  | { kind: 'not-verified' }
  | { kind: 'verified'; checkedAt: string; newerRecords: number }
  | { kind: 'failed'; checkedAt: string; failedSeq: number; failureKind: string }

/**
 * The card's state. "Verified" needs an enabled log and a latest check whose outcome is exactly `Verified`; a failed
 * check needs the record it failed at. Anything else (no check yet, an outcome this screen doesn't know, a failure
 * without its record) is "not verified": the card never claims more than the server stored.
 */
export function integrityState(data: IntegrityData | null | undefined): IntegrityState {
  if (!data?.enabled) return { kind: 'not-enabled' }
  const latest = data.latest
  if (!latest) return { kind: 'not-verified' }
  if (latest.outcome === 'Verified') {
    return { kind: 'verified', checkedAt: latest.checkedAt, newerRecords: Math.max(0, data.newerRecords) }
  }
  if (latest.outcome === 'Failed' && typeof latest.failedSeq === 'number') {
    return { kind: 'failed', checkedAt: latest.checkedAt, failedSeq: latest.failedSeq, failureKind: latest.failureKind ?? '' }
  }
  return { kind: 'not-verified' }
}
