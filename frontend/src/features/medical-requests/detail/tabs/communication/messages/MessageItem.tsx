import { useEffect, useRef, useState } from 'react'
import { AlertTriangle, MoreHorizontal } from 'lucide-react'
import { RichTextView } from '../../../../../../components/communication/RichTextView.tsx'
import { documentSource, plainDocument } from '../../../../../../components/communication/richText.ts'
import { Dialog } from '../../../../../../components/Dialog.tsx'
import { TextareaWithCounter } from '../../../../../../components/form/TextareaWithCounter.tsx'
import { formatMoment } from '../../../../create/format.ts'
import { ct, personDetail, personName, word } from '../communicationText.ts'
import type { PendingMessage } from '../conversation.ts'
import { MESSAGE_MAX_LENGTH, NOTE_KINDS, type Message, type MessageAttachment, type NoteKind } from '../types.ts'
import { AttachmentChip } from './AttachmentChip.tsx'

type MessageItemProps = {
  message: Message
  /** Highlighted and scrolled to: opened from a note or a notification. */
  focused: boolean
  canMarkAsNote: boolean
  onMarkAsNote: (message: Message, kind: NoteKind) => void
  onEdit: (message: Message, body: string) => Promise<string | null>
  onRetract: (message: Message) => Promise<string | null>
  onOpenFile: (message: Message, file: MessageAttachment) => void
  onDownloadFile: (message: Message, file: MessageAttachment) => void
}

/**
 * One message: who wrote it (a clinic contact or crew member for a recorded one, with "via Email" and "Recorded by …"),
 * when, its body as the server parsed it, its files, and the delivery state of an outgoing update. Its menu offers
 * Mark as note, action or decision (ManageNoteItems), Edit within 15 minutes and Retract (the author or recorder).
 */
export function MessageItem({ message, focused, canMarkAsNote, onMarkAsNote, onEdit, onRetract, onOpenFile, onDownloadFile }: MessageItemProps) {
  const [menuOpen, setMenuOpen] = useState(false)
  const [editing, setEditing] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [confirmRetract, setConfirmRetract] = useState(false)
  const item = useRef<HTMLLIElement>(null)
  const menuButton = useRef<HTMLButtonElement>(null)
  const menu = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (focused) {
      item.current?.scrollIntoView({ block: 'center' })
      item.current?.focus()
    }
  }, [focused])

  // The menu closes on Escape or a click elsewhere; Escape returns focus to its button.
  useEffect(() => {
    if (!menuOpen) {
      return
    }
    const onKey = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setMenuOpen(false)
        menuButton.current?.focus()
      }
    }
    const onClick = (event: MouseEvent) => {
      if (!menu.current?.contains(event.target as Node) && !menuButton.current?.contains(event.target as Node)) {
        setMenuOpen(false)
      }
    }
    document.addEventListener('keydown', onKey)
    document.addEventListener('mousedown', onClick)
    menu.current?.querySelector('button')?.focus()
    return () => {
      document.removeEventListener('keydown', onKey)
      document.removeEventListener('mousedown', onClick)
    }
  }, [menuOpen])

  const author = personName(message.author)
  const recorded = message.recordedBy != null
  const actions = [
    ...(canMarkAsNote && !message.retracted
      ? NOTE_KINDS.map((kind) => ({ key: `note-${kind}`, label: ct('message.markAs', { kind: word('notes.kinds', kind).toLowerCase() }), run: () => onMarkAsNote(message, kind) }))
      : []),
    ...(message.editable && !message.retracted
      ? [{ key: 'edit', label: ct('message.edit'), run: () => setEditing(message.body ? documentSource(message.body) : '') }]
      : []),
    ...(message.retractable && !message.retracted ? [{ key: 'retract', label: ct('message.retract'), run: () => setConfirmRetract(true) }] : []),
  ]

  const saveEdit = async () => {
    if (editing === null || !editing.trim()) {
      return
    }
    setBusy(true)
    setError(null)
    const problem = await onEdit(message, editing)
    setBusy(false)
    if (problem) {
      setError(problem)
    } else {
      setEditing(null)
    }
  }

  const retract = async () => {
    setBusy(true)
    setError(null)
    const problem = await onRetract(message)
    setBusy(false)
    setConfirmRetract(false)
    if (problem) {
      setError(problem)
    }
  }

  return (
    <li ref={item} className={`comm-message${message.mine ? ' comm-message--mine' : ''}${focused ? ' comm-message--focused' : ''}`} tabIndex={focused ? -1 : undefined}>
      <div className="comm-message__head">
        <span className="comm-message__author">{message.mine && !recorded ? ct('message.you') : author}</span>
        {personDetail(message.author) ? <span className="comm-message__role">{personDetail(message.author)}</span> : null}
        {recorded ? (
          <span className="comm-badge comm-badge--source" title={ct('message.recordedBy', { name: personName(message.recordedBy) })}>
            {ct('message.via', { source: word('sources', message.source) })}
            <span className="visually-hidden">, {ct('message.recordedBy', { name: personName(message.recordedBy) })}</span>
          </span>
        ) : null}
        <time className="comm-message__time" dateTime={message.receivedAt ?? message.postedAt}>
          {formatMoment(message.receivedAt ?? message.postedAt)}
        </time>
        {message.editedAt && !message.retracted ? <span className="comm-message__edited">({ct('message.edited')})</span> : null}
        {message.delivery ? (
          <span className={`comm-badge comm-badge--${message.delivery.toLowerCase()}`} title={message.delivery === 'Queued' ? ct('delivery.queuedHint') : undefined}>
            {word('delivery', message.delivery)}
          </span>
        ) : null}
        {actions.length > 0 ? (
          <span className="comm-message__menu print-hidden">
            <button
              ref={menuButton}
              type="button"
              className="comm-icon-button"
              aria-label={ct('message.actions', { author })}
              aria-haspopup="menu"
              aria-expanded={menuOpen}
              onClick={() => setMenuOpen((open) => !open)}
            >
              <MoreHorizontal size={16} aria-hidden="true" />
            </button>
            {menuOpen ? (
              <div ref={menu} className="comm-menu" role="menu" aria-label={ct('message.actions', { author })}>
                {actions.map((action) => (
                  <button
                    key={action.key}
                    type="button"
                    role="menuitem"
                    className="comm-menu__item"
                    onClick={() => {
                      setMenuOpen(false)
                      action.run()
                    }}
                  >
                    {action.label}
                  </button>
                ))}
              </div>
            ) : null}
          </span>
        ) : null}
      </div>

      {recorded ? <p className="comm-message__recorded">{ct('message.recordedBy', { name: personName(message.recordedBy) })}</p> : null}

      {message.retracted ? (
        <p className="comm-message__retracted">{ct('message.retracted')}</p>
      ) : editing !== null && message.editable ? (
        <div className="comm-message__edit">
          <TextareaWithCounter label={ct('message.editLabel')} value={editing} onChange={setEditing} maxLength={MESSAGE_MAX_LENGTH} rows={3} hint={ct('message.editWindow')} />
          <div className="comm-actions">
            <button type="button" className="button button--small" onClick={() => setEditing(null)} disabled={busy}>
              {ct('message.cancelEdit')}
            </button>
            <button type="button" className="button button--small button--primary" onClick={() => void saveEdit()} disabled={busy || !editing.trim()}>
              {busy ? ct('composer.sending') : ct('message.saveEdit')}
            </button>
          </div>
        </div>
      ) : message.body ? (
        <RichTextView document={message.body} newTabLabel={ct('newTab')} />
      ) : null}

      {message.looksClinical && !message.retracted ? (
        <p className="comm-message__clinical">
          <AlertTriangle size={14} aria-hidden="true" /> {ct('message.looksClinical')}
        </p>
      ) : null}

      {message.attachments && message.attachments.length > 0 ? (
        <div className="comm-message__files">
          {message.attachments.map((file) => (
            <AttachmentChip
              key={file.id}
              fileName={file.fileName}
              documentType={file.documentType}
              sizeBytes={file.sizeBytes}
              onOpen={() => onOpenFile(message, file)}
              onDownload={() => onDownloadFile(message, file)}
            />
          ))}
        </div>
      ) : null}

      {error ? (
        <p className="comm-error" role="alert">
          {error}
        </p>
      ) : null}

      {confirmRetract ? (
        <Dialog
          title={ct('message.retractTitle')}
          onClose={() => setConfirmRetract(false)}
          actions={
            <>
              <button type="button" className="button" onClick={() => setConfirmRetract(false)} disabled={busy}>
                {ct('details.cancel')}
              </button>
              <button type="button" className="button button--danger" onClick={() => void retract()} disabled={busy}>
                {ct('message.retractConfirm')}
              </button>
            </>
          }
        >
          <p>{ct('message.retractBody')}</p>
        </Dialog>
      ) : null}
    </li>
  )
}

/** A message being sent, shown at once until the server's copy arrives (B7). */
export function PendingMessageItem({ pending }: { pending: PendingMessage }) {
  return (
    <li className="comm-message comm-message--mine comm-message--pending" aria-busy="true">
      <div className="comm-message__head">
        <span className="comm-message__author">{pending.recordedFrom ?? ct('message.you')}</span>
        <span className="comm-message__time">{ct('message.sending')}</span>
      </div>
      <RichTextView document={plainDocument(pending.body)} newTabLabel={ct('newTab')} />
      {pending.files.length > 0 ? (
        <div className="comm-message__files">
          {pending.files.map((file) => (
            <AttachmentChip key={file.id} fileName={file.fileName} documentType={file.documentType} sizeBytes={file.sizeBytes} />
          ))}
        </div>
      ) : null}
    </li>
  )
}
