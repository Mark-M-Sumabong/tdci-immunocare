import { useEffect, useRef, useState } from 'react'
import { FileDropZone } from '../../../components/files/FileDropZone.tsx'
import { formatFileSize } from '../../../components/files/fileSize.ts'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { describeProblem } from '../services/http.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import { AttachmentLimits } from '../types/medicalRequest.ts'
import type { RequestDocumentType } from '../types/requestDetail.ts'
import { docText } from './documentReviewText.ts'
import type { ReviewTarget } from './DocumentReviewDialogs.tsx'
import { classifyReviewProblem } from './reviewProblems.ts'
import { st } from './scheduleDialogShared.ts'

/** A requirement the viewer may upload for (its row offers Upload): a document type of the request's snapshot. */
export type UploadableRequirement = { documentTypeId: number; documentType: string; missing: boolean }

export type FileDialogMode =
  | { kind: 'replace'; document: ReviewTarget }
  | {
      kind: 'upload'
      /** Sent to the requirement upload; the missing ones are listed first. */
      requirements: readonly UploadableRequirement[]
      /** The frame allows a stage upload too: the request's other document types follow, sent as the stage upload. */
      stageUpload: boolean
      /** Chosen first, e.g. from a requirement row's Upload. */
      preferredTypeId?: number
    }

type StageTypes = { kind: 'idle' } | { kind: 'loading' } | { kind: 'loaded'; value: RequestDocumentType[] } | { kind: 'error'; message: string }

type DocumentFileDialogProps = {
  requestId: number
  requestNumber: string
  mode: FileDialogMode
  service: RequestDetailService
  onClose: () => void
  onDone: () => void
  /** The tab reloads (a conflict, or the request moved on); the dialog stays open with its message. */
  onChanged: () => void
}

const REQUIREMENT = 'requirement:'
const STAGE = 'stage:'

/**
 * Replace (a document pending review or rejected, D5) and Upload (missing requirements first, D3) on the Documents
 * tab: one file, checked as in Step 4 (PDF, JPG or PNG, up to 10 MB; the server decides by the content).
 * - Replace sends an Idempotency-Key per attempt, reused after no answer, so a retry never replaces twice.
 * - Upload has no key, as the frame's upload: after no answer it says to check the documents before trying again.
 * - A requirement's type goes to the requirement upload (reviewed before approval); any other type to the stage upload,
 *   unchanged from the Overview's Upload Document.
 */
export function DocumentFileDialog({ requestId, requestNumber, mode, service, onClose, onDone, onChanged }: DocumentFileDialogProps) {
  const [stageTypes, setStageTypes] = useState<StageTypes>(mode.kind === 'upload' && mode.stageUpload ? { kind: 'loading' } : { kind: 'idle' })
  const [choice, setChoice] = useState(() => {
    if (mode.kind !== 'upload') {
      return ''
    }
    const preferred = mode.requirements.find((r) => r.documentTypeId === mode.preferredTypeId) ?? (mode.requirements.length === 1 ? mode.requirements[0] : undefined)
    return preferred ? `${REQUIREMENT}${preferred.documentTypeId}` : ''
  })
  const [file, setFile] = useState<File | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const running = useRef(false)
  const pendingKey = useRef<string | null>(null)
  const loadStageTypes = mode.kind === 'upload' && mode.stageUpload

  useEffect(() => {
    if (!loadStageTypes) {
      return
    }
    const controller = new AbortController()
    service.documentTypes(requestId, controller.signal).then(
      (value) => setStageTypes({ kind: 'loaded', value }),
      (problem: unknown) => {
        if (!controller.signal.aborted) {
          setStageTypes({ kind: 'error', message: describeProblem(problem) })
        }
      },
    )
    return () => controller.abort()
  }, [requestId, service, loadStageTypes])

  const requirementIds = new Set(mode.kind === 'upload' ? mode.requirements.map((r) => r.documentTypeId) : [])
  const otherTypes = stageTypes.kind === 'loaded' ? stageTypes.value.filter((type) => !requirementIds.has(type.id)) : []
  const options =
    mode.kind === 'upload'
      ? [
          ...[...mode.requirements]
            .sort((a, b) => Number(b.missing) - Number(a.missing))
            .map((r) => ({
              value: `${REQUIREMENT}${r.documentTypeId}`,
              label: r.missing ? docText('uploadDialog.missingOption', { name: r.documentType }) : r.documentType,
            })),
          ...otherTypes.map((type) => ({ value: `${STAGE}${type.id}`, label: type.name })),
        ]
      : []
  const chosenStageType = choice.startsWith(STAGE) ? otherTypes.find((type) => `${STAGE}${type.id}` === choice) : undefined
  const clear = (field: string) =>
    setFieldErrors((errors) => {
      const next = { ...errors }
      delete next[field]
      return next
    })

  const chooseFile = (files: File[]) => {
    const next = files[0]
    if (!next) {
      return
    }
    if (next.size > AttachmentLimits.MaxFileBytes) {
      setFile(null)
      setFieldErrors((errors) => ({ ...errors, file: st('upload.fileTooLarge') }))
      return
    }
    setFile(next)
    clear('file')
  }

  const send = async (chosen: File): Promise<void> => {
    if (mode.kind === 'replace') {
      const key = pendingKey.current ?? crypto.randomUUID()
      pendingKey.current = key
      await service.replaceDocument(requestId, mode.document.id, chosen, mode.document.version, key)
      pendingKey.current = null
      return
    }
    const typeId = Number(choice.slice(choice.indexOf(':') + 1))
    if (choice.startsWith(REQUIREMENT)) {
      await service.uploadRequirementDocument(requestId, chosen, typeId)
    } else {
      await service.uploadDocument(requestId, chosen, typeId)
    }
  }

  const submit = async () => {
    if (running.current) {
      return
    }
    const errors: Record<string, string> = {}
    if (mode.kind === 'upload' && choice === '') {
      errors.documentTypeId = st('upload.typeRequired')
    }
    if (!file) {
      errors.file = fieldErrors.file ?? st('upload.fileRequired')
    }
    if (Object.keys(errors).length > 0 || !file) {
      setFieldErrors(errors)
      return
    }
    running.current = true
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      await send(file)
      onDone()
    } catch (problem: unknown) {
      const outcome = classifyReviewProblem(problem, ['file', 'documentTypeId'])
      if (!outcome.keepKey) {
        pendingKey.current = null
      }
      // An upload carries no key, so after no answer the file may already be on the request.
      setError(outcome.keepKey && mode.kind === 'upload' ? st('upload.noAnswer', { message: describeProblem(problem) }) : outcome.message)
      setFieldErrors(outcome.fieldErrors)
      if (outcome.changed) {
        onChanged()
      }
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  const text = (key: string) =>
    mode.kind === 'replace'
      ? docText(`replaceDialog.${key}`, { name: mode.document.fileName, type: mode.document.documentType })
      : docText(`uploadDialog.${key}`, { number: requestNumber })
  return (
    <FormDialog
      title={text('title')}
      description={<p>{text('description')}</p>}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={mode.kind === 'replace' ? text('submit') : st('upload.submit')}
      busyLabel={mode.kind === 'replace' ? text('busy') : st('upload.busy')}
      cancelLabel={st('cancel')}
      busy={busy}
      error={error}
    >
      <div className="schedule-dialog">
        {mode.kind === 'upload' ? (
          <SelectField
            label={st('upload.type')}
            name="documentTypeId"
            options={options}
            placeholder={stageTypes.kind === 'loading' && options.length === 0 ? st('upload.typesLoading') : st('upload.typePlaceholder')}
            value={choice}
            onChange={(value) => {
              setChoice(value)
              clear('documentTypeId')
            }}
            required
            requiredText={st('required')}
            hint={stageTypes.kind === 'error' ? docText('uploadDialog.stageTypesFailed', { message: stageTypes.message }) : undefined}
            error={fieldErrors.documentTypeId}
            disabled={busy}
          />
        ) : null}
        {chosenStageType?.clinical ? (
          <InfoCallout tone="warning" title={st('upload.clinicalTitle')}>
            <p>{st('upload.clinicalWarning')}</p>
          </InfoCallout>
        ) : null}
        <div className="schedule-dialog__file">
          <span className="field__label">{st('upload.file')}</span>
          <FileDropZone
            prompt={st('upload.prompt')}
            browseLabel={st('upload.browse')}
            hint={st('upload.hint')}
            accept={AttachmentLimits.Accept}
            multiple={false}
            disabled={busy}
            error={fieldErrors.file}
            onFiles={chooseFile}
          />
          {file ? (
            <p className="schedule-dialog__chosen" aria-live="polite">
              {st('upload.chosen', { name: file.name, size: formatFileSize(file.size) })}
            </p>
          ) : null}
        </div>
      </div>
    </FormDialog>
  )
}
