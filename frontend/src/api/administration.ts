import { apiFetch } from './apiFetch.ts'

/** Backend: UserSummary (GET /api/users). */
export type UserSummary = {
  id: number
  email: string
  displayName: string
  /** The job title printed under their approvals; null when none is set. */
  title: string | null
  isActive: boolean
  isLockedOut: boolean
  /** ISO timestamp, or null if the user has never signed in. */
  lastLoginAt: string | null
  roles: { id: number; code: string; name: string }[]
}

/** Backend: RoleSummary (GET /api/roles). */
export type RoleSummary = {
  id: number
  code: string
  name: string
  description: string
  isSystem: boolean
  permissions: string[]
}

/** Backend: PermissionInfo (GET /api/permissions). */
export type PermissionInfo = {
  code: string
  module: string
  description: string
}

/** Backend: RequestingUnitView (GET /api/requesting-units), inactive units included. */
export type RequestingUnit = {
  id: number
  code: string
  name: string
  isActive: boolean
}

export const ADMINISTRATION_TIMEOUT_MS = 15_000

function request(path: string, init: RequestInit = {}, signal?: AbortSignal): Promise<Response> {
  const timeout = AbortSignal.timeout(ADMINISTRATION_TIMEOUT_MS)
  return apiFetch(path, {
    ...init,
    headers: { Accept: 'application/json', ...(init.body ? { 'Content-Type': 'application/json' } : {}) },
    signal: signal ? AbortSignal.any([signal, timeout]) : timeout,
  })
}

/**
 * Turns a failed answer into an Error whose message can go on screen. The API's problem details say why a
 * change was refused (e.g. "This change would leave no active user who can manage users").
 */
async function failure(response: Response): Promise<Error> {
  if ([502, 503, 504].includes(response.status)) {
    return new Error('The API is unavailable. Make sure it is running.')
  }
  if (response.status === 403) {
    return new Error('The API refused: your role does not allow managing users.')
  }
  try {
    const problem = (await response.json()) as { title?: unknown; detail?: unknown }
    const text = typeof problem.detail === 'string' ? problem.detail : typeof problem.title === 'string' ? problem.title : null
    if (text) {
      return new Error(`The API refused: ${text}`)
    }
  } catch {
    // Not problem JSON; fall through.
  }
  return new Error(`The API responded with HTTP ${response.status}.`)
}

async function getList<T>(path: string, signal: AbortSignal): Promise<T[]> {
  const response = await request(path, {}, signal)
  if (!response.ok) {
    throw await failure(response)
  }
  const body: unknown = await response.json()
  if (!Array.isArray(body)) {
    throw new Error('The API returned an unexpected response.')
  }
  return body as T[]
}

async function send(path: string, method: 'PUT' | 'POST', body?: unknown): Promise<void> {
  const response = await request(path, { method, body: body === undefined ? undefined : JSON.stringify(body) })
  if (!response.ok) {
    throw await failure(response)
  }
}

export const listUsers = (signal: AbortSignal) => getList<UserSummary>('/api/users', signal)
export const listRoles = (signal: AbortSignal) => getList<RoleSummary>('/api/roles', signal)
export const listPermissions = (signal: AbortSignal) => getList<PermissionInfo>('/api/permissions', signal)

/** Replaces the user's roles; takes effect at their next token refresh (15 minutes at most). */
export const setUserRoles = (userId: number, roleIds: number[]) => send(`/api/users/${userId}/roles`, 'PUT', { roleIds })

/** Deactivating also ends every session of the user. */
export const setUserActive = (userId: number, isActive: boolean) => send(`/api/users/${userId}/active`, 'PUT', { isActive })

/** Null or empty clears it. Documents that were already issued keep the title they had. */
export const setUserTitle = (userId: number, title: string | null) => send(`/api/users/${userId}/title`, 'PUT', { title })

export const unlockUser = (userId: number) => send(`/api/users/${userId}/unlock`, 'POST')

/** The client's requesting units, which are also the teams of Team Requests (medical-request-tracking.md, T-4). */
export const listRequestingUnits = (signal: AbortSignal) => getList<RequestingUnit>('/api/requesting-units', signal)

/** The units whose requests the user sees under Team Requests. */
export async function getUserRequestingUnits(userId: number, signal: AbortSignal): Promise<number[]> {
  const response = await request(`/api/users/${userId}/requesting-units`, {}, signal)
  if (!response.ok) {
    throw await failure(response)
  }
  const body = (await response.json()) as { requestingUnitIds: number[] }
  return body.requestingUnitIds
}

/** Replaces the user's teams; takes effect at once. */
export const setUserRequestingUnits = (userId: number, requestingUnitIds: number[]) =>
  send(`/api/users/${userId}/requesting-units`, 'PUT', { requestingUnitIds })
