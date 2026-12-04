import { useEffect, useState, type ReactNode } from 'react'
import { SessionEndedError } from '../api/apiFetch.ts'
import { describeApiError } from '../api/apiError.ts'
import { CURRENT_USER_TIMEOUT_MS, getCurrentUser, type CurrentUser } from '../api/currentUser.ts'
import { SessionContext } from './sessionContext.ts'
import {
  CALLBACK_PATH,
  completeSignIn,
  getSignedInUser,
  renewAccessToken,
  signIn,
  signInAfterSessionEnded,
  signOut,
  takeSignInNotice,
  userManager,
} from './session.ts'
import './AuthGate.css'

type GateState =
  | { kind: 'signing-in' }
  | { kind: 'signing-out' }
  | { kind: 'ready'; user: CurrentUser }
  | { kind: 'error'; message: string; signInAgain: boolean }

/**
 * Shows the app only to a signed-in user. Without a session it starts the OIDC sign-in, which ends on
 * the sign-in page or (with a valid sign-in cookie) comes straight back to /auth/callback.
 */
export function AuthGate({ children }: { children: ReactNode }) {
  const [state, setState] = useState<GateState>({ kind: 'signing-in' })
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    const { signal } = controller

    const start = async () => {
      if (window.location.pathname === CALLBACK_PATH) {
        try {
          const { returnTo } = await completeSignIn()
          window.history.replaceState(null, '', returnTo)
        } catch {
          if (!signal.aborted) {
            setState({ kind: 'error', message: 'Sign-in could not be completed.', signInAgain: true })
          }
          return
        }
      } else if (!(await getSignedInUser())) {
        if (!signal.aborted) {
          await signIn()
        }
        return
      }

      try {
        const user = await getCurrentUser(signal)
        // Signed in (again): a notice left for the sign-in page is no longer relevant.
        takeSignInNotice()
        setState({ kind: 'ready', user })
      } catch (error) {
        if (signal.aborted || error instanceof SessionEndedError) {
          return
        }
        setState({ kind: 'error', message: describeApiError(error, CURRENT_USER_TIMEOUT_MS), signInAgain: false })
      }
    }

    void start()
    return () => controller.abort()
  }, [attempt])

  useEffect(() => {
    // Automatic renewal runs a minute before expiry. If the access token still expires, the session is
    // over (8-hour limit, signed out elsewhere): stop showing data and go to the sign-in page.
    const onExpired = () => {
      void renewAccessToken().then((token) => {
        if (!token) {
          void signInAfterSessionEnded()
        }
      })
    }
    // Returning with the back button can restore a page from the browser's memory, tokens and data
    // included. Reload instead, so the sign-in check runs again (after sign-out it ends on the sign-in page).
    const onPageShow = (event: PageTransitionEvent) => {
      if (event.persisted) {
        window.location.reload()
      }
    }

    userManager.events.addAccessTokenExpired(onExpired)
    window.addEventListener('pageshow', onPageShow)
    return () => {
      userManager.events.removeAccessTokenExpired(onExpired)
      window.removeEventListener('pageshow', onPageShow)
    }
  }, [])

  if (state.kind === 'ready') {
    const session = {
      user: state.user,
      signOut: () => {
        // The app (and its data) leaves the screen before the browser goes to the sign-out endpoint.
        setState({ kind: 'signing-out' })
        void signOut()
      },
    }
    return <SessionContext.Provider value={session}>{children}</SessionContext.Provider>
  }

  return (
    <main className="auth-gate">
      {state.kind !== 'error' ? (
        <p className="auth-gate__status" role="status">
          {state.kind === 'signing-in' ? 'Signing in…' : 'Signing out…'}
        </p>
      ) : (
        <div className="auth-gate__card" role="alert">
          <h1 className="auth-gate__title">ImmunoCare is not available right now</h1>
          <p className="auth-gate__message">{state.message}</p>
          <button
            type="button"
            className="auth-gate__button"
            onClick={() => {
              if (state.signInAgain) {
                void signIn('/')
              } else {
                setState({ kind: 'signing-in' })
                setAttempt((value) => value + 1)
              }
            }}
          >
            {state.signInAgain ? 'Sign in again' : 'Try again'}
          </button>
        </div>
      )}
    </main>
  )
}
