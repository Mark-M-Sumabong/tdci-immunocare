import { apiFetch } from './apiFetch.ts'

/** One changed column: the value before and after (missing on insert and delete respectively). */
export type ColumnChange = { old?: unknown; new?: unknown }

/** Backend: ChangeEntry (GET /api/audit/changes). */
export type ChangeEntry = {
  id: number
  /** ISO timestamp. */
  occurredAt: string
  /** null: done by the system (API start, command line). */
  userId: number | null
  userName: string | null
  action: 'Insert' | 'Update' | 'Delete'
  /** The table, e.g. "UserRoles". */
  entityType: string
  entityId: number
  changes: Record<string, ColumnChange>
  traceId: string | null
}

/** Backend: AccessEntryView (GET /api/audit/access). */
export type AccessEntry = {
  id: number
  occurredAt: string
  userId: number | null
  userName: string | null
  event: string
  /** "CrewMember" or "User": what kind of records were seen. */
  subjectType: string | null
  subjectIds: number[]
  /** The records seen, with a name (or "#id" when deleted since). */
  subjects: { id: number; name: string }[]
  detail: string | null
  ipAddress: string | null
  traceId: string | null
}

/** Backend: AuditPage<T>. Pass nextBefore as `before` for the next, older page; null on the last page. */
export type AuditPage<T> = { items: T[]; nextBefore: number | null }

/** Backend: PersonMatch (GET /api/audit/people). */
export type PersonMatch = {
  type: 'User' | 'CrewMember'
  id: number
  name: string
  /** Email of a user, employee number of a crew member. */
  detail: string
}

export type ChangeFilter = {
  entityType?: string
  entityId?: number
  userId?: number
  /** ISO timestamps; `to` is exclusive. */
  from?: string
  to?: string
}

export type AccessFilter = {
  event?: string
  userId?: number
  subjectType?: string
  subjectId?: number
  from?: string
  to?: string
}

export const AUDIT_TIMEOUT_MS = 15_000
export const AUDIT_PAGE_SIZE = 50

async function get<T>(path: string, query: Record<string, string | number | undefined>, signal: AbortSignal): Promise<T> {
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(query)) {
    if (value !== undefined && value !== '') {
      params.set(key, String(value))
    }
  }
  const response = await apiFetch(`${path}?${params.toString()}`, {
    headers: { Accept: 'application/json' },
    signal: AbortSignal.any([signal, AbortSignal.timeout(AUDIT_TIMEOUT_MS)]),
  })
  if (!response.ok) {
    if ([502, 503, 504].includes(response.status)) {
      throw new Error('The API is unavailable. Make sure it is running.')
    }
    if (response.status === 403) {
      throw new Error('The API refused: your role does not allow reading the audit log.')
    }
    throw new Error(`The API responded with HTTP ${response.status}.`)
  }
  return (await response.json()) as T
}

export const listChanges = (filter: ChangeFilter, before: number | null, signal: AbortSignal) =>
  get<AuditPage<ChangeEntry>>('/api/audit/changes', { ...filter, before: before ?? undefined, limit: AUDIT_PAGE_SIZE }, signal)

export const listAccess = (filter: AccessFilter, before: number | null, signal: AbortSignal) =>
  get<AuditPage<AccessEntry>>('/api/audit/access', { ...filter, before: before ?? undefined, limit: AUDIT_PAGE_SIZE }, signal)

/** Users (name or email) and crew members (name or employee number); at least 2 characters. */
export const findPeople = (search: string, signal: AbortSignal) => get<PersonMatch[]>('/api/audit/people', { search }, signal)
