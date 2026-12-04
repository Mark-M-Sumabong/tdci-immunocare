export const LOGIN_TIMEOUT_MS = 15_000

const GENERIC_FAILURE = 'The email or password is incorrect, or the account is temporarily locked.'

/**
 * Checks email and password (POST /api/auth/login). On success the API sets the sign-in cookie, which the
 * authorization endpoint then accepts. Rejects with a sentence for the screen.
 */
export async function postLogin(email: string, password: string, signal: AbortSignal): Promise<void> {
  let response: Response
  try {
    response = await fetch('/api/auth/login', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Accept: 'application/problem+json' },
      body: JSON.stringify({ email, password }),
      signal: AbortSignal.any([signal, AbortSignal.timeout(LOGIN_TIMEOUT_MS)]),
    })
  } catch (error) {
    if (error instanceof DOMException && error.name === 'TimeoutError') {
      throw new Error(`The server did not respond within ${LOGIN_TIMEOUT_MS / 1000} seconds. Try again.`, { cause: error })
    }
    throw new Error('ImmunoCare cannot be reached. Check your connection and try again.', { cause: error })
  }

  if (response.ok) {
    return
  }
  if (response.status === 401) {
    // The API gives the same answer for every reason (wrong password, unknown email, locked, inactive).
    const problem = (await response.json().catch(() => null)) as { detail?: unknown } | null
    throw new Error(typeof problem?.detail === 'string' ? problem.detail : GENERIC_FAILURE)
  }
  if (response.status === 400) {
    throw new Error('Enter your email address and password.')
  }
  if (response.status === 429) {
    const seconds = Number(response.headers.get('Retry-After'))
    const wait = Number.isFinite(seconds) && seconds > 0 ? `${Math.ceil(seconds)} seconds` : 'a minute'
    throw new Error(`Too many sign-in attempts. Wait ${wait} and try again.`)
  }
  if ([502, 503, 504].includes(response.status)) {
    throw new Error('ImmunoCare is unavailable right now. Try again in a moment.')
  }
  throw new Error(`Sign-in failed (HTTP ${response.status}). Try again.`)
}
