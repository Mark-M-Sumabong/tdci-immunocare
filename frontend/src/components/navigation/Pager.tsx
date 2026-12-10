import { ChevronLeft, ChevronRight } from 'lucide-react'
import './Pager.css'

type PagerProps = {
  page: number
  /** Whether another page follows (the API's hasMore): there is no total, so there are no page numbers. */
  hasMore: boolean
  onPage: (page: number) => void
  /** Names the navigation, e.g. "Request list pages". */
  label: string
  previousText: string
  nextText: string
  /** The current page as text, e.g. (n) => `Page ${n}`. */
  pageText: (page: number) => string
  disabled?: boolean
  className?: string
}

/** Previous and Next for a list paged without a total count. Hidden when there is only one page. */
export function Pager({ page, hasMore, onPage, label, previousText, nextText, pageText, disabled = false, className }: PagerProps) {
  if (page <= 1 && !hasMore) {
    return null
  }

  return (
    <nav className={`pager${className ? ` ${className}` : ''}`} aria-label={label}>
      <button type="button" className="button button--small" disabled={disabled || page <= 1} onClick={() => onPage(page - 1)}>
        <ChevronLeft size={16} aria-hidden="true" />
        {previousText}
      </button>
      <span className="pager__page">
        {pageText(page)}
      </span>
      <button type="button" className="button button--small" disabled={disabled || !hasMore} onClick={() => onPage(page + 1)}>
        {nextText}
        <ChevronRight size={16} aria-hidden="true" />
      </button>
    </nav>
  )
}
