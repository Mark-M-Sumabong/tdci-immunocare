import { apiFetch } from './apiFetch.ts'

/** Response of GET /api/auth/me (backend: CurrentUserResponse). */
export type CurrentUser = {
  userId: number
  email: string
  displayName: string
  clientId: number
  clientName: string
  /** Names of the user's roles, e.g. ["Medical Officer"]. */
  roles: string[]
  /** Permissions in the current access token: exactly what the API allows right now. */
  permissions: string[]
  /** Whether the user is in a requesting unit now: where Team Requests opens. It grants nothing. */
  inTeam: boolean
}

export const CURRENT_USER_TIMEOUT_MS = 15_000

export async function getCurrentUser(signal: AbortSignal): Promise<CurrentUser> {
  const response = await apiFetch('/api/auth/me', {
    headers: { Accept: 'application/json' },
    signal: AbortSignal.any([signal, AbortSignal.timeout(CURRENT_USER_TIMEOUT_MS)]),
  })

  if ([502, 503, 504].includes(response.status)) {
    throw new Error('The API is unavailable. Make sure it is running.')
  }
  if (!response.ok) {
    throw new Error(`The API responded with HTTP ${response.status}.`)
  }

  const body: unknown = await response.json()
  const user = body as Partial<CurrentUser> | null
  if (
    typeof user?.displayName !== 'string' ||
    typeof user.clientName !== 'string' ||
    typeof user.email !== 'string' ||
    !Array.isArray(user.roles) ||
    !Array.isArray(user.permissions)
  ) {
    throw new Error('The API returned an unexpected response.')
  }
  return body as CurrentUser
}
