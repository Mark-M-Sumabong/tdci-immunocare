import { useEffect, useRef, type ReactNode } from 'react'
import { CircleCheck } from 'lucide-react'
import './SuccessBanner.css'

type SuccessBannerProps = {
  /** The headline (translated), e.g. "Medical Request Submitted Successfully!". */
  title: string
  /** What happens now, in a sentence. */
  message?: string
  /** Extra content under the message, e.g. links. */
  children?: ReactNode
  /** The heading level that fits the page outline (default 2). */
  headingLevel?: 2 | 3
  /**
   * Moves focus to the headline when the banner first shows, so screen readers announce the outcome of the action
   * that led here (the page itself changed). Default true.
   */
  focusOnMount?: boolean
}

/**
 * A green confirmation banner for a finished action. Its headline takes focus when it appears (it is focusable by
 * script only), which announces it without a live region that would repeat on every render.
 */
export function SuccessBanner({ title, message, children, headingLevel = 2, focusOnMount = true }: SuccessBannerProps) {
  const heading = useRef<HTMLHeadingElement>(null)
  useEffect(() => {
    if (focusOnMount) {
      heading.current?.focus()
    }
  }, [focusOnMount])

  const Heading = headingLevel === 3 ? 'h3' : 'h2'
  return (
    <section className="success-banner">
      <CircleCheck className="success-banner__icon" size={28} aria-hidden="true" />
      <div className="success-banner__body">
        <Heading ref={heading} className="success-banner__title" tabIndex={-1}>
          {title}
        </Heading>
        {message ? <p className="success-banner__message">{message}</p> : null}
        {children}
      </div>
    </section>
  )
}
