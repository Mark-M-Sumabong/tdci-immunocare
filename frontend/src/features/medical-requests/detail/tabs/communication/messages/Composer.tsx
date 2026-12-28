import { useCallback, useState } from 'react'
import { Send } from 'lucide-react'
import { RichTextComposer } from '../../../../../../components/communication/RichTextComposer.tsx'
import { looksClinical, type MentionCandidate } from '../../../../../../components/communication/richText.ts'
import { composerTexts, ct, personName } from '../communicationText.ts'
import { contactKey, localDateTimeNow, receivedAtIso } from '../conversation.ts'
import type { CommunicationServices } from '../services/index.ts'
import { MESSAGE_MAX_LENGTH, type MessageFile, type Person, type PostMessageInput, type ThreadSummary } from '../types.ts'
import { RecordExternalToggle, type RecordDraft } from './RecordExternalToggle.tsx'
import { useMessageFiles } from './useMessageFiles.tsx'

type ComposerProps = {
  requestId: number
  thread: ThreadSummary
  services: CommunicationServices
  clinicalKeywords: readonly string[]
  /** PostMessage: write and attach. */
  canPost: boolean
  /** RecordExternalMessage, in a Clinic or Crew thread. */
  canRecord: boolean
  /** Who a message can be recorded from on this thread. */
  recordable: readonly Person[]
  /** B8: on a closed request only Internal Team threads take posts; recorded messages are still allowed. */
  postsRefused: boolean
  onSend: (input: PostMessageInput, display: { files: readonly MessageFile[]; recordedFrom: string | null }) => Promise<string | null>
}

/**
 * The open thread's message box: the shared RichTextComposer with mentions of people who may read this thread, files
 * (uploaded as they are chosen, with a document type; at most 5), the clinical keyword notice in a Standard thread, and
 * "Record a message received" where allowed. Sending clears the box at once; if it fails, the text and files come back
 * with the reason. Rendered with the thread's id as its key, so another thread starts with an empty box.
 */
export function Composer({ requestId, thread, services, clinicalKeywords, canPost, canRecord, recordable, postsRefused, onSend }: ComposerProps) {
  const [text, setText] = useState('')
  const { files, setFiles, uploading, attachment } = useMessageFiles(requestId, services.files, thread.sensitivity === 'Clinical')
  const [record, setRecord] = useState<RecordDraft>({ on: false, contactKey: '', source: 'Email', receivedAt: localDateTimeNow() })
  const [receivedAtError, setReceivedAtError] = useState<string | undefined>(undefined)
  const [error, setError] = useState<string | undefined>(undefined)
  const [sending, setSending] = useState(false)

  const recording = canRecord && record.on
  const writable = canPost && !postsRefused
  const usable = writable || recording

  const searchMentions = useCallback(
    async (query: string, signal: AbortSignal): Promise<MentionCandidate[]> => {
      const people = await services.people.mentionable(requestId, query, { threadId: thread.id }, signal)
      return people.flatMap((person) => (person.userId != null ? [{ userId: person.userId, name: personName(person), detail: person.detail ?? null }] : []))
    },
    [services, requestId, thread.id],
  )

  const clinicalNotice = thread.sensitivity === 'Standard' && looksClinical(text, clinicalKeywords) ? ct('composer.clinicalNotice') : null

  const submit = async () => {
    if (sending || uploading || !usable) {
      return
    }
    if (!text.trim()) {
      setError(ct('composer.empty'))
      return
    }
    let recorded: PostMessageInput['recorded'] = null
    let recordedFrom: string | null = null
    if (recording) {
      const contact = recordable.find((person) => contactKey(person) === record.contactKey)
      const receivedAt = receivedAtIso(record.receivedAt)
      setReceivedAtError(receivedAt ? undefined : ct('record.receivedAtInvalid'))
      if (!contact || contact.contactId == null || !receivedAt || (contact.kind !== 'ClinicContact' && contact.kind !== 'CrewMember')) {
        if (!contact) setError(ct('record.chooseContact'))
        return
      }
      recorded = { contactKind: contact.kind, contactId: contact.contactId, source: record.source, receivedAt }
      recordedFrom = personName(contact)
    }
    const draft = { text, files }
    setSending(true)
    setError(undefined)
    setText('')
    setFiles([])
    const problem = await onSend({ body: draft.text, attachmentIds: draft.files.map((file) => file.id), recorded }, { files: draft.files, recordedFrom })
    setSending(false)
    if (problem) {
      // Rolled back: the text and files come back, with the reason.
      setText(draft.text)
      setFiles(draft.files)
      setError(problem)
    } else if (recording) {
      setRecord((current) => ({ ...current, on: false, receivedAt: localDateTimeNow() }))
    }
  }

  if (!canPost && !canRecord) {
    return null
  }

  return (
    <div className="comm-composer print-hidden">
      {postsRefused && canPost ? <p className="comm-hint">{ct('thread.closedNotice')}</p> : null}
      {canRecord ? (
        <RecordExternalToggle draft={record} onChange={setRecord} contacts={recordable} disabled={sending} receivedAtError={receivedAtError} />
      ) : null}
      {usable ? (
        <RichTextComposer
          label={ct('composer.labelIn', { subject: thread.subject })}
          hideLabel
          value={text}
          onChange={(value) => {
            setText(value)
            if (error) setError(undefined)
          }}
          onSubmit={() => void submit()}
          maxLength={MESSAGE_MAX_LENGTH}
          texts={composerTexts()}
          placeholder={ct('composer.placeholder')}
          disabled={sending}
          error={error}
          notice={clinicalNotice}
          searchMentions={recording ? undefined : searchMentions}
          attachment={attachment}
          footer={
            <div className="comm-actions">
              <button type="button" className="button button--primary" onClick={() => void submit()} disabled={sending || uploading}>
                <Send size={16} aria-hidden="true" />
                {sending ? ct('composer.sending') : ct('composer.send')}
              </button>
            </div>
          }
        />
      ) : null}
    </div>
  )
}
