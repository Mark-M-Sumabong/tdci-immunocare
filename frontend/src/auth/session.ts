import { InMemoryWebStorage, UserManager, WebStorageStateStore, type User } from 'oidc-client-ts'

/**
 * Sign-in for the ImmunoCare app: the standard OIDC authorization-code flow with PKCE against the API's
 * own token server (Module 10a). Because it is plain OIDC, Microsoft Entra ID or Amazon Cognito could
 * replace that server later by changing `authority` and `client_id`.
 *
 * Tokens are kept in memory only, never in localStorage or sessionStorage, so a script injected into the
 * page cannot read them from storage later. Reloading the page or opening a new tab therefore runs the
 * sign-in flow again; while the 8-hour sign-in cookie is valid that is a quick redirect with no form.
 */
const origin = window.location.origin

export const CALLBACK_PATH = '/auth/callback'
export const LOGIN_PATH = '/login'

export const userManager = new UserManager({
  authority: origin,
  client_id: 'immunocare-spa',
  redirect_uri: `${origin}${CALLBACK_PATH}`,
  post_logout_redirect_uri: `${origin}/`,
  response_type: 'code',
  // offline_access: a refresh token, used to renew the 15-minute access token without leaving the page.
  scope: 'openid profile email offline_access',
  userStore: new WebStorageStateStore({ store: new InMemoryWebStorage() }),
  // Only the PKCE verifier and state of a sign-in in progress; removed when the callback completes.
  stateStore: new WebStorageStateStore({ store: window.sessionStorage }),
  // Renews about a minute before the access token expires, using the refresh token (no hidden iframe).
  automaticSilentRenew: true,
  // The token server has no userinfo, session-check or revocation endpoints; the app calls /api/auth/me.
  loadUserInfo: false,
  monitorSession: false,
  revokeTokensOnSignout: false,
})

/** What the app remembers across the sign-in redirect: where to return afterwards. */
type SignInState = { returnTo: string }

function currentLocation(): string {
  return window.location.pathname + window.location.search + window.location.hash
}

/** Why the sign-in page is being shown, so it can say so. Kept for this tab only and read once. */
export type SignInNotice = 'session-ended' | 'signed-out'
const NOTICE_KEY = 'immunocare.signInNotice'

function setSignInNotice(notice: SignInNotice): void {
  window.sessionStorage.setItem(NOTICE_KEY, notice)
}

export function takeSignInNotice(): SignInNotice | null {
  const notice = window.sessionStorage.getItem(NOTICE_KEY)
  window.sessionStorage.removeItem(NOTICE_KEY)
  return notice === 'session-ended' || notice === 'signed-out' ? notice : null
}

/** Leaves the page for the authorization endpoint; it returns to `returnTo` once signed in. */
export function signIn(returnTo: string = currentLocation()): Promise<void> {
  const state: SignInState = { returnTo: isAppPath(returnTo) ? returnTo : '/' }
  return userManager.signinRedirect({ state })
}

/** The session ended while the app was open: sign in again, then come back to this page. */
let ending: Promise<void> | null = null
export function signInAfterSessionEnded(): Promise<void> {
  ending ??= (async () => {
    setSignInNotice('session-ended')
    await userManager.removeUser()
    await signIn()
  })()
  return ending
}

/** Ends the sign-in session on the server (revoking the user's refresh tokens), then shows the sign-in page. */
export async function signOut(): Promise<void> {
  setSignInNotice('signed-out')
  try {
    await userManager.signoutRedirect()
  } catch {
    // Server unreachable: still forget the tokens locally.
    await userManager.removeUser()
    window.location.assign('/')
  }
}

/** Completes the redirect back from the authorization endpoint. Runs once, even under React StrictMode. */
let callback: Promise<{ user: User; returnTo: string }> | null = null
export function completeSignIn(): Promise<{ user: User; returnTo: string }> {
  callback ??= userManager.signinRedirectCallback().then((user) => {
    const state = user.state as Partial<SignInState> | undefined
    const returnTo = typeof state?.returnTo === 'string' && isAppPath(state.returnTo) ? state.returnTo : '/'
    return { user, returnTo }
  })
  return callback
}

/** The signed-in user with a current access token, or null. */
export async function getSignedInUser(): Promise<User | null> {
  const user = await userManager.getUser()
  return user && !user.expired ? user : null
}

/** Gets a fresh access token with the refresh token; null if the session has ended. Shared by parallel callers. */
let renewal: Promise<string | null> | null = null
export function renewAccessToken(): Promise<string | null> {
  renewal ??= userManager
    .signinSilent()
    .then((user) => user?.access_token ?? null, () => null)
    .finally(() => {
      renewal = null
    })
  return renewal
}

/** The current access token, renewed first if it has expired; null if signed out. */
export async function getAccessToken(): Promise<string | null> {
  const user = await userManager.getUser()
  if (!user) {
    return null
  }
  return user.expired ? renewAccessToken() : user.access_token
}

/** A path inside this app (not another site, not the sign-in pages themselves). */
function isAppPath(path: string): boolean {
  if (!path.startsWith('/') || path.startsWith('//') || path.startsWith('/\\')) {
    return false
  }
  const { pathname } = new URL(path, origin)
  return pathname !== LOGIN_PATH && pathname !== CALLBACK_PATH
}

/**
 * The sign-in page continues to the URL in its `returnUrl` parameter. Only this site's own authorization
 * endpoint is accepted, so a crafted link cannot send the user to another site after they sign in.
 */
export function safeAuthorizeUrl(returnUrl: string | null): string | null {
  if (!returnUrl || !returnUrl.startsWith('/') || returnUrl.startsWith('//') || returnUrl.startsWith('/\\')) {
    return null
  }
  const url = new URL(returnUrl, origin)
  return url.origin === origin && url.pathname === '/connect/authorize' ? url.pathname + url.search : null
}
