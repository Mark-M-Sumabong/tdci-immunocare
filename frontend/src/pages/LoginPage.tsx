import { Eye, EyeOff, ShieldPlus } from 'lucide-react'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { postLogin } from '../api/login.ts'
import { safeAuthorizeUrl, signIn, type SignInNotice } from '../auth/session.ts'
import './LoginPage.css'

const noticeText: Record<SignInNotice, string> = {
  'session-ended': 'Your session has ended. Sign in again to continue.',
  'signed-out': 'You have signed out.',
}

type LoginPageProps = {
  /** Why the user is here, if the app sent them (signed out, session ended). */
  notice: SignInNotice | null
}

/**
 * ImmunoCare's own sign-in form. The authorization endpoint sends signed-out users here with
 * ?returnUrl=/connect/authorize?...; after the password is accepted the browser goes back there to finish
 * the OIDC sign-in.
 */
export function LoginPage({ notice }: LoginPageProps) {
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [showPassword, setShowPassword] = useState(false)
  const [submitting, setSubmitting] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const controller = useRef<AbortController | null>(null)
  const passwordInput = useRef<HTMLInputElement>(null)

  useEffect(() => () => controller.current?.abort(), [])

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault()
    if (submitting) {
      return
    }
    setSubmitting(true)
    setError(null)
    controller.current = new AbortController()

    try {
      await postLogin(email.trim(), password, controller.current.signal)
    } catch (failure) {
      if (controller.current.signal.aborted) {
        return
      }
      setError(failure instanceof Error ? failure.message : 'Sign-in failed. Try again.')
      setPassword('')
      setSubmitting(false)
      passwordInput.current?.focus()
      return
    }

    // Password accepted: finish the OIDC sign-in. The button stays disabled while the browser leaves.
    setPassword('')
    const returnUrl = safeAuthorizeUrl(new URLSearchParams(window.location.search).get('returnUrl'))
    if (returnUrl) {
      window.location.assign(returnUrl)
    } else {
      await signIn('/')
    }
  }

  return (
    <main className="login">
      <div className="login__panel">
        <div className="login__brand">
          <ShieldPlus className="login__brand-icon" size={40} aria-hidden="true" />
          <div>
            <div className="login__brand-name">
              ImmunoCare<sup>®</sup>
            </div>
            <div className="login__brand-tagline">Medical Management &amp; Workforce Readiness Intelligence</div>
          </div>
        </div>

        <form className="login__card" onSubmit={(event) => void submit(event)}>
          <h1 className="login__title">Sign in</h1>

          {notice && !error && (
            <p className="login__notice" role="status">
              {noticeText[notice]}
            </p>
          )}
          {error && (
            <p className="login__error" role="alert">
              {error}
            </p>
          )}

          <label className="login__field">
            <span className="login__label">Email address</span>
            <input
              className="login__input"
              type="email"
              name="email"
              autoComplete="username"
              inputMode="email"
              spellCheck={false}
              required
              autoFocus
              maxLength={256}
              value={email}
              onChange={(event) => setEmail(event.target.value)}
              disabled={submitting}
            />
          </label>

          <label className="login__field">
            <span className="login__label">Password</span>
            <span className="login__password">
              <input
                ref={passwordInput}
                className="login__input"
                type={showPassword ? 'text' : 'password'}
                name="password"
                autoComplete="current-password"
                required
                maxLength={128}
                value={password}
                onChange={(event) => setPassword(event.target.value)}
                disabled={submitting}
              />
              <button
                type="button"
                className="login__reveal"
                aria-label={showPassword ? 'Hide password' : 'Show password'}
                aria-pressed={showPassword}
                onClick={() => setShowPassword((shown) => !shown)}
                disabled={submitting}
              >
                {showPassword ? <EyeOff size={18} aria-hidden="true" /> : <Eye size={18} aria-hidden="true" />}
              </button>
            </span>
          </label>

          <button type="submit" className="login__submit" disabled={submitting}>
            {submitting ? 'Signing in…' : 'Sign in'}
          </button>

          <p className="login__help">Forgot your password or locked out? Contact your ImmunoCare administrator.</p>
        </form>

        <p className="login__footer">For authorised users only. Crew medical information is confidential.</p>
      </div>
    </main>
  )
}
