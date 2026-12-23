import { ShieldAlert, ShieldCheck, ShieldOff, ShieldQuestion } from 'lucide-react'
import { Panel } from '../Panel.tsx'
import { integrityState, type IntegrityData } from './integrityStatus.ts'
import './IntegrityStatusCard.css'

export type IntegrityStatusTexts = {
  title: string
  /** e.g. "Audit trail verified: complete and tamper-evident". */
  verified: string
  /** e.g. (time) => `Checked ${time}`. */
  checkedAt: (time: string) => string
  /** e.g. (n) => `${n} newer records not yet checked`. */
  newerRecords: (count: number) => string
  /** e.g. "Integrity not verified yet." */
  notVerified: string
  /** e.g. (seq, kind) => `Integrity check failed at record #${seq} (${kind})`, with the kind already translated. */
  failed: (seq: number, kind: string) => string
  /** The failure kinds as text: `Changed`, `Missing`, `OutOfOrder`; an unknown kind is shown as sent. */
  failureKinds: Readonly<Record<string, string>>
  /** e.g. "Integrity checking isn't available." */
  notEnabled: string
  verifyNow: string
  verifying: string
}

type IntegrityStatusCardProps = {
  /** The server's latest check; null while it hasn't loaded (shown as not verified). */
  data: IntegrityData | null
  texts: IntegrityStatusTexts
  /** Formats the check's time for the viewer (time zone and language are the caller's). */
  formatTime: (iso: string) => string
  /** Shows "Verify now"; only for a viewer allowed to run a check. */
  canVerify?: boolean
  onVerify?: () => void
  verifying?: boolean
  /** A failed request to verify, as text. */
  error?: string
  className?: string
}

const ICONS = {
  verified: ShieldCheck,
  failed: ShieldAlert,
  'not-verified': ShieldQuestion,
  'not-enabled': ShieldOff,
} as const

/**
 * The result of the latest integrity check of a hash-chained log: verified with its time (and how many records came
 * since), failed at a named record, not verified yet, or not enabled. It never says "verified" without a stored passing
 * check (see `integrityState`). "Verify now" runs a check when the viewer may.
 */
export function IntegrityStatusCard({
  data,
  texts,
  formatTime,
  canVerify = false,
  onVerify,
  verifying = false,
  error,
  className,
}: IntegrityStatusCardProps) {
  const state = integrityState(data)
  const Icon = ICONS[state.kind]

  let message: string
  let details: string[] = []
  switch (state.kind) {
    case 'verified':
      message = texts.verified
      details = [texts.checkedAt(formatTime(state.checkedAt)), ...(state.newerRecords > 0 ? [texts.newerRecords(state.newerRecords)] : [])]
      break
    case 'failed':
      message = texts.failed(state.failedSeq, texts.failureKinds[state.failureKind] ?? state.failureKind)
      details = [texts.checkedAt(formatTime(state.checkedAt))]
      break
    case 'not-verified':
      message = texts.notVerified
      break
    default:
      message = texts.notEnabled
  }

  return (
    <Panel title={texts.title} className={`integrity-card integrity-card--${state.kind}${className ? ` ${className}` : ''}`}>
      <div className="integrity-card__body" role={state.kind === 'failed' ? 'alert' : 'status'}>
        <span className="integrity-card__icon" aria-hidden="true">
          <Icon size={22} />
        </span>
        <div className="integrity-card__text">
          <p className="integrity-card__message">{message}</p>
          {details.map((line) => (
            <p key={line} className="integrity-card__detail">
              {line}
            </p>
          ))}
        </div>
      </div>
      {canVerify && onVerify && state.kind !== 'not-enabled' ? (
        <div className="integrity-card__actions">
          <button type="button" className="button button--small" onClick={onVerify} disabled={verifying} aria-busy={verifying || undefined}>
            {verifying ? texts.verifying : texts.verifyNow}
          </button>
        </div>
      ) : null}
      {error ? (
        <p className="integrity-card__error" role="alert">
          {error}
        </p>
      ) : null}
    </Panel>
  )
}
