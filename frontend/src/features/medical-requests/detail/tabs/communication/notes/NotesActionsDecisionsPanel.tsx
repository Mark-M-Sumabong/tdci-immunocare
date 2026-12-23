import { useState } from 'react'
import { Plus } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { formatDate, formatMoment } from '../../../../create/format.ts'
import { documentSource, plainText } from '../../../../../../components/communication/richText.ts'
import { ct, personName, word } from '../communicationText.ts'
import { isOverdue, localToday, visibleNotes } from '../conversation.ts'
import { NOTE_KINDS, type NoteItem, type NoteItemsData, type NoteKind, type UpdateNoteItemInput } from '../types.ts'
import type { Load } from '../useCommunication.ts'

type NotesActionsDecisionsPanelProps = {
  notes: Load<NoteItemsData>
  canManage: boolean
  onAdd: (kind: NoteKind) => void
  onEdit: (item: NoteItem) => void
  onUpdate: (itemId: number, input: UpdateNoteItemInput) => Promise<string | null>
  onOpenSource: (threadId: number, messageId: number) => void
  onRetry: () => void
}

/**
 * Key notes, actions and decisions (B5): filtered by kind with counts; open actions first by due date, overdue ones
 * marked; an action is ticked done in place. An item made from a message links back to it.
 */
export function NotesActionsDecisionsPanel({ notes, canManage, onAdd, onEdit, onUpdate, onOpenSource, onRetry }: NotesActionsDecisionsPanelProps) {
  const [filter, setFilter] = useState<NoteKind | 'all'>('all')
  const [error, setError] = useState<string | null>(null)
  const today = localToday()

  const counts = notes.kind === 'loaded' ? notes.value.counts : null
  const countOf = (kind: NoteKind) => (counts ? (kind === 'KeyNote' ? counts.keyNote : kind === 'Action' ? counts.action : counts.decision) : 0)

  const toggleDone = async (item: NoteItem) => {
    setError(null)
    const problem = await onUpdate(item.id, {
      version: item.version,
      text: documentSource(item.text),
      assigneeUserId: item.assignee?.userId ?? null,
      dueDate: item.dueDate ?? null,
      done: !item.done,
    })
    if (problem) setError(problem)
  }

  return (
    <Panel
      title={ct('notes.title')}
      className="comm-panel"
      action={
        canManage ? (
          <button type="button" className="button button--small print-hidden" onClick={() => onAdd(filter === 'all' ? 'KeyNote' : filter)}>
            <Plus size={16} aria-hidden="true" />
            {ct('notes.add')}
          </button>
        ) : null
      }
    >
      {notes.kind === 'loading' ? (
        <p className="comm-status" role="status">
          {ct('loading')}
        </p>
      ) : notes.kind === 'error' ? (
        <div className="comm-error" role="alert">
          {notes.message}{' '}
          <button type="button" className="button button--small" onClick={onRetry}>
            {ct('retry')}
          </button>
        </div>
      ) : (
        <>
          <div className="comm-filters comm-filters--compact print-hidden" role="group" aria-label={ct('notes.filterLabel')}>
            <button type="button" className="comm-filter" aria-pressed={filter === 'all'} onClick={() => setFilter('all')}>
              {ct('notes.all')} <span className="comm-count">{notes.value.items.length}</span>
            </button>
            {NOTE_KINDS.map((kind) => (
              <button key={kind} type="button" className="comm-filter" aria-pressed={filter === kind} onClick={() => setFilter(kind)}>
                {word('notes.kindsPlural', kind)} <span className="comm-count">{countOf(kind)}</span>
              </button>
            ))}
          </div>
          {error ? (
            <p className="comm-error" role="alert">
              {error}
            </p>
          ) : null}
          {visibleNotes(notes.value.items, filter).length === 0 ? (
            <p className="comm-status">{ct('notes.none')}</p>
          ) : (
            <ul className="comm-notes">
              {visibleNotes(notes.value.items, filter).map((item) => {
                const text = plainText(item.text)
                const overdue = isOverdue(item, today)
                return (
                  <li key={item.id} className={`comm-note comm-note--${item.kind.toLowerCase()}${item.done ? ' comm-note--done' : ''}`}>
                    <div className="comm-note__head">
                      <span className={`comm-badge comm-badge--${item.kind.toLowerCase()}`}>{word('notes.kinds', item.kind)}</span>
                      {overdue ? <span className="comm-badge comm-badge--failed">{ct('notes.overdue')}</span> : null}
                      {canManage ? (
                        <button type="button" className="comm-link print-hidden" onClick={() => onEdit(item)}>
                          {ct('notes.edit')}
                        </button>
                      ) : null}
                    </div>
                    {item.kind === 'Action' ? (
                      <label className="comm-check">
                        <input
                          type="checkbox"
                          checked={item.done}
                          disabled={!canManage}
                          onChange={() => void toggleDone(item)}
                          aria-label={ct('notes.markDone', { text: text.slice(0, 60) })}
                        />
                        <span className="comm-note__text">{text}</span>
                      </label>
                    ) : (
                      <p className="comm-note__text">{text}</p>
                    )}
                    <p className="comm-note__meta">
                      {item.assignee ? <span>{ct('notes.assignee', { name: personName(item.assignee) })}</span> : null}
                      {item.dueDate ? <span>{ct('notes.due', { date: formatDate(item.dueDate) })}</span> : null}
                      {item.done && item.doneAt ? <span>{ct('notes.doneBy', { time: formatMoment(item.doneAt) })}</span> : null}
                    </p>
                    <p className="comm-note__meta">
                      <span>{ct('notes.by', { name: personName(item.createdBy), time: formatMoment(item.createdAt) })}</span>
                      {item.sourceMessageId != null && item.sourceThreadId != null ? (
                        <button type="button" className="comm-link print-hidden" onClick={() => onOpenSource(item.sourceThreadId as number, item.sourceMessageId as number)}>
                          {ct('notes.openSource')}
                        </button>
                      ) : null}
                    </p>
                  </li>
                )
              })}
            </ul>
          )}
        </>
      )}
    </Panel>
  )
}
