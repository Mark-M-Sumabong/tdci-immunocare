import { useCallback, useEffect, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { LoaderCircle, Search, X } from 'lucide-react'
import { describedBy, useFieldIds } from './fieldIds.ts'
import { FieldLabel, FieldMessages } from './FieldMessages.tsx'
import './form.css'
import './AsyncSearchSelect.css'

/** One page of results from the caller's search function. */
export type SearchPage<T> = {
  items: readonly T[]
  hasMore: boolean
}

/** Every text the component shows or announces; defaults are English, callers pass translations. */
export type AsyncSearchSelectTexts = {
  loading: string
  noResults: string
  loadMore: string
  clear: string
  failed: string
  /** Announced after each search, e.g. "12 results, more available". */
  results: (count: number, hasMore: boolean) => string
  /** Shown while fewer than minChars characters are typed. */
  typeMore: (minChars: number) => string
}

const DEFAULT_TEXTS: AsyncSearchSelectTexts = {
  loading: 'Searching…',
  noResults: 'No matches found.',
  loadMore: 'Show more results',
  clear: 'Clear selection',
  failed: 'The search failed. Try again.',
  results: (count, hasMore) => `${count} ${count === 1 ? 'result' : 'results'}${hasMore ? ', more available' : ''}`,
  typeMore: (minChars) => `Type at least ${minChars} characters to search.`,
}

type AsyncSearchSelectProps<T> = {
  label: string
  /** The chosen item, or null. */
  value: T | null
  onChange: (value: T | null) => void
  /**
   * Fetches one page (1-based) of matches for the typed text. Abort the request when `signal` fires: a newer search
   * has started. A rejected promise shows the "failed" message.
   */
  search: (text: string, page: number, signal: AbortSignal) => Promise<SearchPage<T>>
  getKey: (item: T) => string | number
  /** The text shown in the box once the item is chosen. */
  getLabel: (item: T) => string
  /** How an item looks in the list (default: its label). */
  renderOption?: (item: T) => ReactNode
  id?: string
  name?: string
  placeholder?: string
  required?: boolean
  requiredText?: string
  hint?: ReactNode
  error?: string
  disabled?: boolean
  onBlur?: () => void
  /** Wait this long after the last keystroke before searching (default 300 ms). */
  debounceMs?: number
  /** Characters needed before searching (default 0: an empty box lists the first page). */
  minChars?: number
  texts?: Partial<AsyncSearchSelectTexts>
}

type Status = 'idle' | 'loading' | 'loaded' | 'failed'

/**
 * A search box that finds items on the server as you type and lets you choose one (e.g. Crew / Employee). It follows
 * the WAI-ARIA combobox pattern: the input keeps focus, Up and Down move through the results (aria-activedescendant),
 * Enter chooses, Escape closes and restores the chosen item's text. Results load in pages ("Show more results").
 * Searches are debounced, and an older search is aborted when a newer one starts, so results never arrive out of order.
 */
export function AsyncSearchSelect<T>({
  label,
  value,
  onChange,
  search,
  getKey,
  getLabel,
  renderOption,
  id,
  name,
  placeholder,
  required,
  requiredText,
  hint,
  error,
  disabled,
  onBlur,
  debounceMs = 300,
  minChars = 0,
  texts: textOverrides,
}: AsyncSearchSelectProps<T>) {
  const texts = { ...DEFAULT_TEXTS, ...textOverrides }
  const ids = useFieldIds(id)
  const listboxId = `${ids.control}-listbox`
  const statusId = `${ids.control}-status`

  const [open, setOpen] = useState(false)
  // While editing, the box shows what the user types; otherwise the chosen item's label.
  const [editing, setEditing] = useState(false)
  const [text, setText] = useState('')
  const [items, setItems] = useState<readonly T[]>([])
  const [page, setPage] = useState(0)
  const [hasMore, setHasMore] = useState(false)
  const [status, setStatus] = useState<Status>('idle')
  const [activeIndex, setActiveIndex] = useState(-1)

  const input = useRef<HTMLInputElement>(null)
  const listbox = useRef<HTMLUListElement>(null)
  const pending = useRef<AbortController | null>(null)
  // The caller's search function changes identity on every render; searches always use the latest one.
  const latestSearch = useRef(search)
  useEffect(() => {
    latestSearch.current = search
  })

  const query = editing ? text.trim() : ''
  const shownText = editing ? text : value ? getLabel(value) : ''
  const tooShort = query.length < minChars
  const optionCount = items.length + (hasMore ? 1 : 0)

  const load = useCallback(async (searchText: string, pageNumber: number) => {
    pending.current?.abort()
    const controller = new AbortController()
    pending.current = controller
    setStatus('loading')
    try {
      const result = await latestSearch.current(searchText, pageNumber, controller.signal)
      if (controller.signal.aborted) {
        return
      }

      setItems((previous) => (pageNumber === 1 ? result.items : [...previous, ...result.items]))
      setHasMore(result.hasMore)
      setPage(pageNumber)
      setStatus('loaded')
      if (pageNumber === 1) {
        setActiveIndex(-1)
      }
    } catch {
      if (!controller.signal.aborted) {
        setStatus('failed')
      }
    }
  }, [])

  // Search (page 1) shortly after the text changes while the list is open.
  useEffect(() => {
    if (!open) {
      return
    }

    const timer = window.setTimeout(() => {
      if (tooShort) {
        pending.current?.abort()
        setItems([])
        setHasMore(false)
        setStatus('idle')
      } else {
        void load(query, 1)
      }
    }, debounceMs)
    return () => window.clearTimeout(timer)
  }, [open, query, tooShort, debounceMs, load])

  // Abandon a running search when the component goes away.
  useEffect(() => () => pending.current?.abort(), [])

  // Keep the highlighted option visible while moving with the keyboard.
  useEffect(() => {
    if (activeIndex >= 0) {
      listbox.current?.querySelector(`#${CSS.escape(optionId(activeIndex))}`)?.scrollIntoView({ block: 'nearest' })
    }
    // optionId depends only on the field id, which never changes.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [activeIndex])

  function optionId(index: number) {
    return `${ids.control}-option-${index}`
  }

  function close() {
    setOpen(false)
    setEditing(false)
    setActiveIndex(-1)
  }

  function choose(item: T) {
    onChange(item)
    close()
  }

  function loadMore() {
    if (status !== 'loading') {
      void load(query, page + 1)
    }
  }

  function activate(index: number) {
    if (index === items.length) {
      loadMore()
    } else if (items[index] !== undefined) {
      choose(items[index])
    }
  }

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    switch (event.key) {
      case 'ArrowDown':
        event.preventDefault()
        if (!open) {
          setOpen(true)
        } else if (optionCount > 0) {
          setActiveIndex((index) => Math.min(index + 1, optionCount - 1))
        }
        break
      case 'ArrowUp':
        event.preventDefault()
        if (open && optionCount > 0) {
          setActiveIndex((index) => Math.max(index - 1, 0))
        }
        break
      case 'Enter':
        if (open && activeIndex >= 0) {
          event.preventDefault()
          activate(activeIndex)
        }
        break
      case 'Escape':
        if (open) {
          event.preventDefault()
          close()
        }
        break
    }
  }

  const selectedKey = value === null ? undefined : getKey(value)
  const announcement =
    status === 'loading'
      ? texts.loading
      : status === 'failed'
        ? texts.failed
        : status === 'loaded' && open
          ? items.length === 0
            ? texts.noResults
            : texts.results(items.length, hasMore)
          : ''

  return (
    <div className="field async-select">
      <FieldLabel ids={ids} required={required} requiredText={requiredText}>
        {label}
      </FieldLabel>
      <div className="async-select__box">
        <Search className="async-select__search-icon" size={16} aria-hidden="true" />
        <input
          ref={input}
          id={ids.control}
          name={name}
          className="field__control async-select__input"
          type="text"
          role="combobox"
          autoComplete="off"
          spellCheck={false}
          aria-autocomplete="list"
          aria-expanded={open}
          aria-controls={listboxId}
          aria-activedescendant={open && activeIndex >= 0 ? optionId(activeIndex) : undefined}
          aria-required={required || undefined}
          aria-invalid={error ? true : undefined}
          aria-describedby={describedBy(ids, hint, error)}
          placeholder={placeholder}
          disabled={disabled}
          value={shownText}
          onChange={(event) => {
            setEditing(true)
            setText(event.target.value)
            setOpen(true)
          }}
          onFocus={() => setOpen(true)}
          onClick={() => setOpen(true)}
          onBlur={() => {
            close()
            onBlur?.()
          }}
          onKeyDown={onKeyDown}
        />
        {status === 'loading' ? <LoaderCircle className="async-select__spinner" size={16} aria-hidden="true" /> : null}
        {value !== null && !disabled ? (
          <button
            type="button"
            className="async-select__clear"
            aria-label={texts.clear}
            onMouseDown={(event) => event.preventDefault()}
            onClick={() => {
              onChange(null)
              setText('')
              setEditing(true)
              input.current?.focus()
            }}
          >
            <X size={14} aria-hidden="true" />
          </button>
        ) : null}
        {open ? (
          // Pressing inside the list must not move focus away from the input (which would close it).
          <div className="async-select__popup" onMouseDown={(event) => event.preventDefault()}>
            <ul ref={listbox} id={listboxId} role="listbox" aria-labelledby={ids.label} className="async-select__list">
              {items.map((item, index) => {
                const key = getKey(item)
                return (
                  <li
                    key={key}
                    id={optionId(index)}
                    role="option"
                    aria-selected={key === selectedKey}
                    className={`async-select__option${index === activeIndex ? ' async-select__option--active' : ''}${key === selectedKey ? ' async-select__option--selected' : ''}`}
                    onClick={() => choose(item)}
                    onMouseMove={() => setActiveIndex(index)}
                  >
                    {renderOption ? renderOption(item) : getLabel(item)}
                  </li>
                )
              })}
              {hasMore ? (
                <li
                  id={optionId(items.length)}
                  role="option"
                  aria-selected={false}
                  className={`async-select__option async-select__more${activeIndex === items.length ? ' async-select__option--active' : ''}`}
                  onClick={loadMore}
                  onMouseMove={() => setActiveIndex(items.length)}
                >
                  {texts.loadMore}
                </li>
              ) : null}
            </ul>
            {status === 'loading' && items.length === 0 ? <p className="async-select__message">{texts.loading}</p> : null}
            {status === 'failed' ? <p className="async-select__message async-select__message--error">{texts.failed}</p> : null}
            {status === 'loaded' && items.length === 0 ? <p className="async-select__message">{texts.noResults}</p> : null}
            {tooShort ? <p className="async-select__message">{texts.typeMore(minChars)}</p> : null}
          </div>
        ) : null}
      </div>
      <FieldMessages ids={ids} hint={hint} error={error} />
      <span id={statusId} className="visually-hidden" role="status" aria-live="polite">
        {announcement}
      </span>
    </div>
  )
}
