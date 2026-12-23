import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Send } from 'lucide-react'
import { RichTextComposer } from '../../../../../../components/communication/RichTextComposer.tsx'
import { looksClinical, type MentionCandidate } from '../../../../../../components/communication/richText.ts'
import { SelectField } from '../../../../../../components/form/SelectField.tsx'
import { AttachmentLimits } from '../../../../types/medicalRequest.ts'
import { composerTexts, ct, personName, problemText } from '../communicationText.ts'
import { contactKey, localDateTimeNow, receivedAtIso } from '../conversation.ts'
import type { CommunicationServices } from '../services/index.ts'
import { MAX_FILES_PER_MESSAGE, MESSAGE_MAX_LENGTH, type DocumentType, type MessageFile, type Person, type PostMessageInput, type ThreadSummary } from '../types.ts'
import { AttachmentChip } from './AttachmentChip.tsx'
import { RecordExternalToggle, type RecordDraft } from './RecordExternalToggle.tsx'

type Upload = { key: string; name: string; size: number; state: 'uploading' } | { key: string; name: string; size: number; state: 'failed'; message: string }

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
  const [files, setFiles] = useState<MessageFile[]>([])
  const [uploads, setUploads] = useState<Upload[]>([])
  const [types, setTypes] = useState<DocumentType[] | null>(null)
  const [typesError, setTypesError] = useState<string | null>(null)
  const [typeId, setTypeId] = useState('')
  const [fileError, setFileError] = useState<string | undefined>(undefined)
  const [record, setRecord] = useState<RecordDraft>({ on: false, contactKey: '', source: 'Email', receivedAt: localDateTimeNow() })
  const [receivedAtError, setReceivedAtError] = useState<string | undefined>(undefined)
  const [error, setError] = useState<string | undefined>(undefined)
  const [sending, setSending] = useState(false)
  const uploadCounter = useRef(0)

  const recording = canRecord && record.on
  const writable = canPost && !postsRefused
  const usable = writable || recording

  // The document types, loaded once the files are first wanted. A Standard thread can't take clinical files (B3).
  const loadTypes = useCallback(() => {
    if (types !== null) {
      return
    }
    services.files.documentTypes(requestId).then(
      (value) => setTypes(value),
      (problem) => setTypesError(problemText(problem)),
    )
  }, [types, services, requestId])
  const usableTypes = useMemo(() => (types ?? []).filter((type) => thread.sensitivity === 'Clinical' || !type.clinical), [types, thread.sensitivity])

  const searchMentions = useCallback(
    async (query: string, signal: AbortSignal): Promise<MentionCandidate[]> => {
      const people = await services.people.mentionable(requestId, query, { threadId: thread.id }, signal)
      return people.flatMap((person) => (person.userId != null ? [{ userId: person.userId, name: personName(person), detail: person.detail ?? null }] : []))
    },
    [services, requestId, thread.id],
  )

  const addFiles = (chosen: File[]) => {
    setFileError(undefined)
    const type = Number(typeId)
    if (!type) {
      setFileError(ct('composer.files.chooseType'))
      return
    }
    if (files.length + uploads.filter((upload) => upload.state === 'uploading').length + chosen.length > MAX_FILES_PER_MESSAGE) {
      setFileError(ct('composer.files.tooMany'))
      return
    }
    for (const file of chosen) {
      uploadCounter.current += 1
      const key = `upload-${uploadCounter.current}`
      setUploads((list) => [...list, { key, name: file.name, size: file.size, state: 'uploading' }])
      services.files.upload(requestId, file, type).then(
        (uploaded) => {
          setUploads((list) => list.filter((upload) => upload.key !== key))
          setFiles((list) => [...list, uploaded])
        },
        (problem) =>
          setUploads((list) => list.map((upload) => (upload.key === key ? { key, name: file.name, size: file.size, state: 'failed', message: problemText(problem) } : upload))),
      )
    }
  }

  const clinicalNotice = thread.sensitivity === 'Standard' && looksClinical(text, clinicalKeywords) ? ct('composer.clinicalNotice') : null
  const busyUploading = uploads.some((upload) => upload.state === 'uploading')

  const submit = async () => {
    if (sending || busyUploading || !usable) {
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
          attachment={{
            prompt: ct('composer.files.prompt'),
            browseLabel: ct('composer.files.browse'),
            hint: ct('composer.files.hint'),
            accept: AttachmentLimits.Accept,
            error: fileError ?? typesError ?? undefined,
            disabled: files.length >= MAX_FILES_PER_MESSAGE,
            onFiles: addFiles,
            children: (
              <>
                {types === null && !typesError ? <LoadOnMount load={loadTypes} /> : null}
                {usableTypes.length > 0 ? (
                  <SelectField
                    label={ct('composer.files.type')}
                    value={typeId}
                    onChange={setTypeId}
                    placeholder={ct('composer.files.chooseType')}
                    options={usableTypes.map((type) => ({ value: String(type.id), label: type.name }))}
                  />
                ) : null}
              </>
            ),
            attached:
              files.length > 0 || uploads.length > 0 ? (
                  <div className="comm-message__files">
                    {files.map((file) => (
                      <AttachmentChip
                        key={file.id}
                        fileName={file.fileName}
                        documentType={file.documentType}
                        sizeBytes={file.sizeBytes}
                        onRemove={() => setFiles((list) => list.filter((item) => item.id !== file.id))}
                      />
                    ))}
                    {uploads.map((upload) => (
                      <AttachmentChip
                        key={upload.key}
                        fileName={upload.name}
                        documentType=""
                        sizeBytes={upload.size}
                        status={upload.state === 'uploading' ? ct('composer.files.uploading') : ct('composer.files.failed', { message: upload.message })}
                        onRemove={upload.state === 'failed' ? () => setUploads((list) => list.filter((item) => item.key !== upload.key)) : undefined}
                      />
                    ))}
                  </div>
                ) : null,
          }}
          footer={
            <div className="comm-actions">
              <button type="button" className="button button--primary" onClick={() => void submit()} disabled={sending || busyUploading}>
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

/** Runs `load` once when shown: the document types are fetched when the files are first opened. */
function LoadOnMount({ load }: { load: () => void }) {
  useEffect(() => {
    load()
  }, [load])
  return null
}
