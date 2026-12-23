import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from 'react'
import { AtSign, Bold, Italic, Link2, List, Paperclip } from 'lucide-react'
import { FileDropZone } from '../files/FileDropZone.tsx'
import {
  insertLink,
  insertMention,
  mentionQueryAt,
  toggleList,
  wrapSelection,
  type MentionCandidate,
  type TextEdit,
} from './richText.ts'
import './communication.css'

/** Every text the composer shows or announces; the caller passes them in its own language. */
export type RichTextComposerTexts = {
  toolbar: string
  bold: string
  italic: string
  list: string
  link: string
  /** The link text used when nothing is selected. */
  linkPlaceholder: string
  mention: string
  attach: string
  mentionList: string
  mentionSearching: string
  mentionNone: string
  mentionFailed: string
  /** "Ctrl+Enter to send" (or ⌘ on a Mac). */
  sendHint: string
  /** "120 of 4,000 characters". */
  counter: (length: number, max: number) => string
}

/** The drop zone shown under the text when Attach is pressed. */
export type ComposerAttachment = {
  prompt: string
  browseLabel: string
  hint: string
  accept: string
  error?: string
  disabled?: boolean
  onFiles: (files: File[]) => void
  /** Shown with the zone only, e.g. a document-type select. */
  children?: ReactNode
  /** Always shown, open or not: the files already on the message. */
  attached?: ReactNode
}

type RichTextComposerProps = {
  label: string
  /** Hide the label visually (it is still read); e.g. when the thread's name says what the box is for. */
  hideLabel?: boolean
  value: string
  onChange: (value: string) => void
  /** Ctrl+Enter (⌘+Enter on a Mac). The caller decides whether there is anything to send. */
  onSubmit?: () => void
  maxLength: number
  texts: RichTextComposerTexts
  placeholder?: string
  rows?: number
  disabled?: boolean
  error?: string
  /** A non-blocking note under the text, e.g. the clinical keyword notice; announced politely. */
  notice?: ReactNode
  /** Finds people for the `@` picker; without it there is no picker and no Mention button. */
  searchMentions?: (query: string, signal: AbortSignal) => Promise<readonly MentionCandidate[]>
  /** Without it there is no Attach button. */
  attachment?: ComposerAttachment
  /** Below everything, e.g. the Send button row. */
  footer?: ReactNode
}

type Picker =
  | { kind: 'closed' }
  | { kind: 'open'; query: string; start: number; status: 'searching' | 'loaded' | 'failed'; items: readonly MentionCandidate[]; active: number }

/** How long typing pauses before the picker searches. */
const MENTION_DEBOUNCE_MS = 200

/**
 * The message box of the Notes & Communication tab (B2): the small format through a toolbar (bold, italic, a list, a
 * link), an `@` picker fed by the server's list of people who may be mentioned, files through the shared drop zone, and
 * Ctrl/⌘+Enter to send. The toolbar is one tab stop; the arrow keys move inside it. The picker follows the combobox
 * pattern: the text keeps focus, Up and Down move, Enter or Tab chooses, Escape closes.
 */
export function RichTextComposer({
  label,
  hideLabel = false,
  value,
  onChange,
  onSubmit,
  maxLength,
  texts,
  placeholder,
  rows = 3,
  disabled = false,
  error,
  notice,
  searchMentions,
  attachment,
  footer,
}: RichTextComposerProps) {
  const id = useId()
  const listId = `${id}-mentions`
  const hintId = `${id}-hint`
  const errorId = `${id}-error`
  const noticeId = `${id}-notice`
  const area = useRef<HTMLTextAreaElement>(null)
  const [picker, setPicker] = useState<Picker>({ kind: 'closed' })
  const [showAttach, setShowAttach] = useState(false)
  const [toolbarFocus, setToolbarFocus] = useState(0)
  const toolbarButtons = useRef<(HTMLButtonElement | null)[]>([])
  // The selection to restore once React has written the new value.
  const pendingSelection = useRef<{ start: number; end: number } | null>(null)

  useEffect(() => {
    const selection = pendingSelection.current
    if (selection && area.current) {
      area.current.setSelectionRange(selection.start, selection.end)
      pendingSelection.current = null
    }
  }, [value])

  // Search for the typed `@` query, debounced; a newer query aborts the older one.
  const query = picker.kind === 'open' ? picker.query : null
  useEffect(() => {
    if (query === null || !searchMentions) {
      return
    }
    const controller = new AbortController()
    const timer = window.setTimeout(() => {
      searchMentions(query, controller.signal).then(
        (items) => setPicker((current) => (current.kind === 'open' && current.query === query ? { ...current, status: 'loaded', items, active: 0 } : current)),
        () => {
          if (!controller.signal.aborted) {
            setPicker((current) => (current.kind === 'open' && current.query === query ? { ...current, status: 'failed', items: [] } : current))
          }
        },
      )
    }, MENTION_DEBOUNCE_MS)
    return () => {
      window.clearTimeout(timer)
      controller.abort()
    }
  }, [query, searchMentions])

  const apply = (edit: TextEdit) => {
    pendingSelection.current = { start: edit.selectionStart, end: edit.selectionEnd }
    onChange(edit.text.slice(0, maxLength))
    area.current?.focus()
  }

  const selection = () => ({ start: area.current?.selectionStart ?? value.length, end: area.current?.selectionEnd ?? value.length })

  /** Opens, updates or closes the picker for the text before the caret. */
  const track = (text: string, caret: number) => {
    if (!searchMentions) {
      return
    }
    const typed = mentionQueryAt(text, caret)
    setPicker((current) => {
      if (!typed) {
        return { kind: 'closed' }
      }
      if (current.kind === 'open' && current.query === typed.query && current.start === typed.start) {
        return current
      }
      return { kind: 'open', query: typed.query, start: typed.start, status: 'searching', items: [], active: 0 }
    })
  }

  const choose = (candidate: MentionCandidate) => {
    if (picker.kind !== 'open') {
      return
    }
    const caret = area.current?.selectionStart ?? value.length
    apply(insertMention(value, picker.start, caret, candidate))
    setPicker({ kind: 'closed' })
  }

  const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (picker.kind === 'open') {
      const count = picker.items.length
      if (event.key === 'ArrowDown' && count > 0) {
        event.preventDefault()
        setPicker({ ...picker, active: (picker.active + 1) % count })
        return
      }
      if (event.key === 'ArrowUp' && count > 0) {
        event.preventDefault()
        setPicker({ ...picker, active: (picker.active - 1 + count) % count })
        return
      }
      if ((event.key === 'Enter' || event.key === 'Tab') && count > 0 && !event.ctrlKey && !event.metaKey) {
        event.preventDefault()
        choose(picker.items[picker.active])
        return
      }
      if (event.key === 'Escape') {
        event.preventDefault()
        setPicker({ kind: 'closed' })
        return
      }
    }
    if (event.key === 'Enter' && (event.ctrlKey || event.metaKey) && onSubmit) {
      event.preventDefault()
      onSubmit()
    }
  }

  type ToolKey = 'bold' | 'italic' | 'list' | 'link' | 'mention' | 'attach'
  type Tool = { key: ToolKey; label: string; icon: ReactNode; pressed?: boolean }
  // The tools are data; `runTool` acts on the textarea only when one is clicked (refs are never read while rendering).
  const tools: readonly Tool[] = [
    { key: 'bold', label: texts.bold, icon: <Bold size={16} /> },
    { key: 'italic', label: texts.italic, icon: <Italic size={16} /> },
    { key: 'list', label: texts.list, icon: <List size={16} /> },
    { key: 'link', label: texts.link, icon: <Link2 size={16} /> },
    ...(searchMentions ? [{ key: 'mention' as const, label: texts.mention, icon: <AtSign size={16} /> }] : []),
    ...(attachment ? [{ key: 'attach' as const, label: texts.attach, icon: <Paperclip size={16} />, pressed: showAttach }] : []),
  ]
  const runTool = (key: ToolKey) => {
    const { start, end } = selection()
    switch (key) {
      case 'bold':
        return apply(wrapSelection(value, start, end, '**'))
      case 'italic':
        return apply(wrapSelection(value, start, end, '*'))
      case 'list':
        return apply(toggleList(value, start, end))
      case 'link':
        return apply(insertLink(value, start, end, texts.linkPlaceholder))
      case 'mention': {
        const before = value.slice(0, start)
        const at = before.length === 0 || /\s$/.test(before) ? '@' : ' @'
        const edit = { text: `${before}${at}${value.slice(end)}`, selectionStart: start + at.length, selectionEnd: start + at.length }
        apply(edit)
        track(edit.text, edit.selectionStart)
        return
      }
      case 'attach':
        return setShowAttach((shown) => !shown)
    }
  }

  const onToolbarKey = (event: KeyboardEvent<HTMLDivElement>) => {
    const last = tools.length - 1
    const move = (index: number) => {
      event.preventDefault()
      setToolbarFocus(index)
      toolbarButtons.current[index]?.focus()
    }
    if (event.key === 'ArrowRight') move(toolbarFocus >= last ? 0 : toolbarFocus + 1)
    else if (event.key === 'ArrowLeft') move(toolbarFocus <= 0 ? last : toolbarFocus - 1)
    else if (event.key === 'Home') move(0)
    else if (event.key === 'End') move(last)
  }

  const open = picker.kind === 'open'
  const activeId = open && picker.items.length > 0 ? `${listId}-${picker.active}` : undefined
  const describedBy = [hintId, notice ? noticeId : null, error ? errorId : null].filter(Boolean).join(' ')

  return (
    <div className={`composer${disabled ? ' composer--disabled' : ''}${error ? ' composer--error' : ''}`}>
      <label htmlFor={`${id}-text`} className={hideLabel ? 'visually-hidden' : 'composer__label'}>
        {label}
      </label>
      <div className="composer__toolbar" role="toolbar" aria-label={texts.toolbar} aria-controls={`${id}-text`} onKeyDown={onToolbarKey}>
        {tools.map((tool, index) => (
          <button
            key={tool.key}
            ref={(element) => {
              toolbarButtons.current[index] = element
            }}
            type="button"
            className="composer__tool"
            tabIndex={index === Math.min(toolbarFocus, tools.length - 1) ? 0 : -1}
            aria-label={tool.label}
            title={tool.label}
            aria-pressed={tool.pressed}
            disabled={disabled}
            onFocus={() => setToolbarFocus(index)}
            onClick={() => runTool(tool.key)}
          >
            <span aria-hidden="true">{tool.icon}</span>
          </button>
        ))}
      </div>
      <div className="composer__field">
        <textarea
          ref={area}
          id={`${id}-text`}
          className="composer__text"
          value={value}
          rows={rows}
          maxLength={maxLength}
          placeholder={placeholder}
          disabled={disabled}
          aria-invalid={error ? true : undefined}
          aria-describedby={describedBy}
          aria-autocomplete={searchMentions ? 'list' : undefined}
          aria-expanded={searchMentions ? open : undefined}
          aria-controls={open ? listId : undefined}
          aria-activedescendant={activeId}
          onChange={(event) => {
            onChange(event.target.value)
            track(event.target.value, event.target.selectionStart)
          }}
          onSelect={(event) => track(event.currentTarget.value, event.currentTarget.selectionStart)}
          onKeyDown={onKeyDown}
          onBlur={() => setPicker({ kind: 'closed' })}
        />
        {open ? (
          <div className="composer__mentions">
            <ul id={listId} role="listbox" aria-label={texts.mentionList}>
              {picker.items.map((candidate, index) => (
                <li
                  key={candidate.userId}
                  id={`${listId}-${index}`}
                  role="option"
                  aria-selected={index === picker.active}
                  className={`composer__mention${index === picker.active ? ' composer__mention--active' : ''}`}
                  // Chosen on mouse down, before the text loses focus and closes the list.
                  onMouseDown={(event) => {
                    event.preventDefault()
                    choose(candidate)
                  }}
                >
                  <span className="composer__mention-name">{candidate.name}</span>
                  {candidate.detail ? <span className="composer__mention-detail">{candidate.detail}</span> : null}
                </li>
              ))}
            </ul>
            {picker.status !== 'loaded' || picker.items.length === 0 ? (
              <p className="composer__mention-status" role="status">
                {picker.status === 'searching' ? texts.mentionSearching : picker.status === 'failed' ? texts.mentionFailed : texts.mentionNone}
              </p>
            ) : null}
          </div>
        ) : null}
      </div>
      <div className="composer__meta">
        <span id={hintId}>{onSubmit ? texts.sendHint : null}</span>
        <span aria-hidden="true">{texts.counter(value.length, maxLength)}</span>
      </div>
      {/* Always present, so a notice that appears while typing is announced. */}
      <div id={noticeId} className={notice ? 'composer__notice' : undefined} role="status">
        {notice}
      </div>
      {error ? (
        <p id={errorId} className="composer__error">
          {error}
        </p>
      ) : null}
      {attachment && showAttach ? (
        <div className="composer__attach">
          <FileDropZone
            prompt={attachment.prompt}
            browseLabel={attachment.browseLabel}
            hint={attachment.hint}
            accept={attachment.accept}
            error={attachment.error}
            disabled={attachment.disabled || disabled}
            onFiles={attachment.onFiles}
          />
          {attachment.children}
          {attachment.attached}
        </div>
      ) : attachment?.attached ? (
        <div className="composer__attach">{attachment.attached}</div>
      ) : null}
      {footer}
    </div>
  )
}
