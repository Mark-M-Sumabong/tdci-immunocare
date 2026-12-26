import { ChevronLeft, ChevronRight } from 'lucide-react'
import { pageNumbers } from './pageNumbers.ts'
import './NumberedPager.css'

export type NumberedPagerTexts = {
  /** Names the navigation, e.g. "Request pages". */
  label: string
  previous: string
  next: string
  /** How a number is read out, e.g. (n) => `Page ${n}`. */
  page: (page: number) => string
}

type NumberedPagerProps = {
  page: number
  pageCount: number
  onPage: (page: number) => void
  texts: NumberedPagerTexts
  disabled?: boolean
}

/** Previous, page numbers and Next, for a list whose total is known. Hidden when there is only one page. */
export function NumberedPager({ page, pageCount, onPage, texts, disabled = false }: NumberedPagerProps) {
  if (pageCount <= 1) {
    return null
  }
  return (
    <nav className="numbered-pager print-hidden" aria-label={texts.label}>
      <button type="button" className="button button--small" disabled={disabled || page <= 1} onClick={() => onPage(page - 1)}>
        <ChevronLeft size={16} aria-hidden="true" />
        {texts.previous}
      </button>
      <ol className="numbered-pager__pages">
        {pageNumbers(page, pageCount).map((slot, index) =>
          slot === 'gap' ? (
            <li key={`gap-${index}`} className="numbered-pager__gap" aria-hidden="true">
              …
            </li>
          ) : (
            <li key={slot}>
              <button
                type="button"
                className={`button button--small numbered-pager__page${slot === page ? ' numbered-pager__page--current' : ''}`}
                aria-label={texts.page(slot)}
                aria-current={slot === page ? 'page' : undefined}
                disabled={disabled}
                onClick={() => (slot === page ? undefined : onPage(slot))}
              >
                {slot}
              </button>
            </li>
          ),
        )}
      </ol>
      <button type="button" className="button button--small" disabled={disabled || page >= pageCount} onClick={() => onPage(page + 1)}>
        {texts.next}
        <ChevronRight size={16} aria-hidden="true" />
      </button>
    </nav>
  )
}
