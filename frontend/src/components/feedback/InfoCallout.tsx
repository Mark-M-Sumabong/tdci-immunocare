import type { ReactNode } from 'react'
import { AlertTriangle, CheckCircle2, Info, XCircle } from 'lucide-react'
import './InfoCallout.css'

export type CalloutTone = 'info' | 'success' | 'warning' | 'danger'

type InfoCalloutProps = {
  tone?: CalloutTone
  title?: string
  /** Replaces the tone's default icon. */
  icon?: ReactNode
  children: ReactNode
  className?: string
}

const defaultIcons: Record<CalloutTone, ReactNode> = {
  info: <Info size={18} />,
  success: <CheckCircle2 size={18} />,
  warning: <AlertTriangle size={18} />,
  danger: <XCircle size={18} />,
}

/**
 * A tinted box that explains something on the page. It is static text (role="note"), not an alert: it is not
 * announced when it appears. Use a live region for messages that report the result of an action.
 */
export function InfoCallout({ tone = 'info', title, icon, children, className }: InfoCalloutProps) {
  return (
    <div className={`info-callout info-callout--${tone}${className ? ` ${className}` : ''}`} role="note">
      <span className="info-callout__icon" aria-hidden="true">
        {icon ?? defaultIcons[tone]}
      </span>
      <div className="info-callout__body">
        {title ? <p className="info-callout__title">{title}</p> : null}
        <div className="info-callout__content">{children}</div>
      </div>
    </div>
  )
}
