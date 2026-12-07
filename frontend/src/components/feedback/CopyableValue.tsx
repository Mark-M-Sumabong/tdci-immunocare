import { useEffect, useRef, useState } from 'react'
import { Check, Copy } from 'lucide-react'
import './CopyableValue.css'

type CopyableValueProps = {
  value: string
  /** The copy button's accessible name (translated), e.g. "Copy request number". */
  copyLabel: string
  /** Announced and shown briefly after copying, e.g. "Copied". */
  copiedLabel: string
  /** Announced when the browser refuses to copy, e.g. "Couldn't copy. Select the number and copy it." */
  failedLabel: string
  className?: string
}

type CopyState = 'idle' | 'copied' | 'failed'

/** How long the "Copied" confirmation stays. */
const CONFIRMATION_MS = 2000

/**
 * A value (e.g. a request number) with a button that copies it. The value stays selectable text, so it can be copied
 * by hand when the clipboard isn't available (it needs a secure context). The outcome is announced politely.
 */
export function CopyableValue({ value, copyLabel, copiedLabel, failedLabel, className }: CopyableValueProps) {
  const [state, setState] = useState<CopyState>('idle')
  const timer = useRef<number | undefined>(undefined)
  useEffect(() => () => window.clearTimeout(timer.current), [])

  const copy = async () => {
    window.clearTimeout(timer.current)
    try {
      if (!navigator.clipboard) {
        throw new Error('Clipboard unavailable')
      }
      await navigator.clipboard.writeText(value)
      setState('copied')
    } catch {
      setState('failed')
    }
    timer.current = window.setTimeout(() => setState('idle'), CONFIRMATION_MS)
  }

  return (
    <span className={`copyable-value${className ? ` ${className}` : ''}`}>
      <span className="copyable-value__text">{value}</span>
      <button type="button" className="copyable-value__button" onClick={() => void copy()} aria-label={copyLabel} title={copyLabel}>
        {state === 'copied' ? <Check size={14} aria-hidden="true" /> : <Copy size={14} aria-hidden="true" />}
      </button>
      <span className={`copyable-value__status copyable-value__status--${state}`} role="status" aria-live="polite">
        {state === 'copied' ? copiedLabel : state === 'failed' ? failedLabel : ''}
      </span>
    </span>
  )
}
