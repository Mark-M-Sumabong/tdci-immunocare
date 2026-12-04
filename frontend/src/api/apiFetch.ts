import { getAccessToken, renewAccessToken, signInAfterSessionEnded } from '../auth/session.ts'

/** The session ended (8-hour limit, signed out elsewhere, account deactivated); the app is signing in again. */
export class SessionEndedError extends Error {
  constructor() {
    super('Your session has ended. Taking you to the sign-in page…')
    this.name = 'SessionEndedError'
  }
}

function withToken(init: RequestInit, token: string | null): RequestInit {
  const headers = new Headers(init.headers)
  if (token) {
    headers.set('Authorization', `Bearer ${token}`)
  }
  return { ...init, headers }
}

/**
 * fetch() for ImmunoCare API calls: adds the access token. A 401 means the token was not accepted; the
 * token is renewed once and the call retried, and if that fails too the user is sent to sign in again.
 */
export async function apiFetch(path: string, init: RequestInit = {}): Promise<Response> {
  const response = await fetch(path, withToken(init, await getAccessToken()))
  if (response.status !== 401) {
    return response
  }

  const renewed = await renewAccessToken()
  if (renewed) {
    const retry = await fetch(path, withToken(init, renewed))
    if (retry.status !== 401) {
      return retry
    }
  }

  void signInAfterSessionEnded()
  throw new SessionEndedError()
}
