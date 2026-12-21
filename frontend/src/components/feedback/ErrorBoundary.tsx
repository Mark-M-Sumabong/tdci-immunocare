import { Component, type ErrorInfo, type ReactNode } from 'react'
import { CircleAlert, RefreshCw, RotateCcw } from 'lucide-react'
import { t } from '../../i18n/i18n.ts'
import './ErrorBoundary.css'

/** How much of the screen the boundary guards; picks the message and whether a reload is offered. */
export type ErrorBoundaryScope = 'section' | 'page' | 'app'

type ErrorBoundaryProps = {
  scope: ErrorBoundaryScope
  /** When this value changes (e.g. the route or the tab), a shown error is cleared and the children render again. */
  resetKey?: unknown
  children: ReactNode
}

type ErrorBoundaryState = { failed: boolean; resetKey: unknown }

/**
 * Catches a rendering error below it, so one failing part (for example an unexpected API value) shows a message
 * instead of blanking the whole app (production-readiness-review.md, P1-9). The error goes to the browser console only:
 * it may hold data from the screen, so it is never sent anywhere. Errors in event handlers and requests are not
 * render errors; the screens already show those themselves.
 */
export class ErrorBoundary extends Component<ErrorBoundaryProps, ErrorBoundaryState> {
  state: ErrorBoundaryState = { failed: false, resetKey: this.props.resetKey }

  static getDerivedStateFromError(): Partial<ErrorBoundaryState> {
    return { failed: true }
  }

  static getDerivedStateFromProps(props: ErrorBoundaryProps, state: ErrorBoundaryState): Partial<ErrorBoundaryState> | null {
    return Object.is(props.resetKey, state.resetKey) ? null : { failed: false, resetKey: props.resetKey }
  }

  componentDidCatch(error: unknown, info: ErrorInfo): void {
    console.error('A part of the screen failed to render.', error, info.componentStack)
  }

  private readonly retry = () => this.setState({ failed: false })

  render() {
    if (!this.state.failed) {
      return this.props.children
    }
    const { scope } = this.props
    return (
      <div className={`error-boundary error-boundary--${scope}`} role="alert">
        <CircleAlert className="error-boundary__icon" size={20} aria-hidden="true" />
        <div className="error-boundary__text">
          <p className="error-boundary__title">{t('app.error.title')}</p>
          <p className="error-boundary__message">{t(`app.error.${scope}`)}</p>
        </div>
        <div className="error-boundary__actions">
          {scope === 'app' ? (
            <button type="button" className="button button--primary" onClick={() => window.location.reload()}>
              <RefreshCw size={16} aria-hidden="true" />
              {t('app.error.reload')}
            </button>
          ) : (
            <button type="button" className="button" onClick={this.retry}>
              <RotateCcw size={16} aria-hidden="true" />
              {t('app.error.retry')}
            </button>
          )}
        </div>
      </div>
    )
  }
}
