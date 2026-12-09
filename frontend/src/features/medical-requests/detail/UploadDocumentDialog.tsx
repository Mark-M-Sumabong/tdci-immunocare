import { useEffect, useRef, useState } from 'react'
import { FileDropZone } from '../../../components/files/FileDropZone.tsx'
import { formatFileSize } from '../../../components/files/fileSize.ts'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { describeProblem } from '../services/http.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import { AttachmentLimits } from '../types/medicalRequest.ts'
import type { RequestDocumentType, StageDocumentUploaded } from '../types/requestDetail.ts'
import { classifyCommandProblem, st, withoutFields } from './scheduleDialogShared.ts'

/** Chosen first when the request is waiting on the clinic: the clinic's confirmation is what is usually uploaded. */
const DEFAULT_TYPE_CODE = 'APPOINTMENT_CONFIRMATION'

type TypesState = { kind: 'loading' } | { kind: 'loaded'; value: RequestDocumentType[] } | { kind: 'error'; message: string }

type UploadDocumentDialogProps = {
  requestId: number
  requestNumber: string
  /** The type chosen first; the clinic's confirmation when left out. */
  preferredTypeCode?: string
  service: RequestDetailService
  onClose: () => void
  onUploaded: (document: StageDocumentUploaded) => void
  /** The request no longer takes documents: the page reloads it. */
  onChanged: () => void
}

/**
 * Upload Document (S6): one file at the request's current stage, checked as in Step 4 (PDF, JPG or PNG, up to
 * 10 MB; the server decides by the content). An upload can't be removed, so the dialog never sends twice by itself.
 * A clinical type (M6) carries a warning: without view-clinical-documents the uploader can't open it afterwards.
 */
export function UploadDocumentDialog({
  requestId,
  requestNumber,
  preferredTypeCode = DEFAULT_TYPE_CODE,
  service,
  onClose,
  onUploaded,
  onChanged,
}: UploadDocumentDialogProps) {
  const [types, setTypes] = useState<TypesState>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [typeId, setTypeId] = useState('')
  const [file, setFile] = useState<File | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const running = useRef(false)

  useEffect(() => {
    const controller = new AbortController()
    service.documentTypes(requestId, controller.signal).then(
      (value) => {
        setTypes({ kind: 'loaded', value })
        const preferred = value.find((type) => type.code === preferredTypeCode) ?? (value.length === 1 ? value[0] : undefined)
        setTypeId((current) => (current === '' && preferred ? String(preferred.id) : current))
      },
      (problem: unknown) => {
        if (!controller.signal.aborted) {
          setTypes({ kind: 'error', message: describeProblem(problem) })
        }
      },
    )
    return () => controller.abort()
  }, [requestId, service, preferredTypeCode, attempt])

  const chosenType = types.kind === 'loaded' ? types.value.find((type) => String(type.id) === typeId) : undefined
  const clear = (field: string) => setFieldErrors((errors) => withoutFields(errors, field))

  const choose = (files: File[]) => {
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

  const submit = async () => {
    if (running.current) {
      return
    }
    const errors: Record<string, string> = {}
    if (typeId === '') {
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
      onUploaded(await service.uploadDocument(requestId, file, Number(typeId)))
    } catch (problem: unknown) {
      const outcome = classifyCommandProblem(problem, ['file', 'documentTypeId'])
      // Uploads carry no Idempotency-Key, so after no answer the file may already be on the request.
      setError(outcome.keepKey ? st('upload.noAnswer', { message: describeProblem(problem) }) : outcome.message)
      setFieldErrors(outcome.fieldErrors)
      if (outcome.changed) {
        onChanged()
      }
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  return (
    <FormDialog
      title={st('upload.title', { number: requestNumber })}
      description={<p>{st('upload.description')}</p>}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={st('upload.submit')}
      busyLabel={st('upload.busy')}
      cancelLabel={st('cancel')}
      busy={busy}
      error={error}
    >
      <div className="schedule-dialog">
        <SelectField
          label={st('upload.type')}
          name="documentTypeId"
          options={(types.kind === 'loaded' ? types.value : []).map((type) => ({ value: String(type.id), label: type.name }))}
          placeholder={types.kind === 'loading' ? st('upload.typesLoading') : st('upload.typePlaceholder')}
          value={typeId}
          onChange={(value) => {
            setTypeId(value)
            clear('documentTypeId')
          }}
          required
          requiredText={st('required')}
          error={fieldErrors.documentTypeId ?? (types.kind === 'error' ? st('upload.typesFailed', { message: types.message }) : undefined)}
          disabled={busy || types.kind !== 'loaded'}
        />
        {chosenType?.clinical ? (
          <InfoCallout tone="warning" title={st('upload.clinicalTitle')}>
            <p>{st('upload.clinicalWarning')}</p>
          </InfoCallout>
        ) : null}
        {types.kind === 'error' ? (
          <button type="button" className="button button--small" onClick={() => setAttempt((n) => n + 1)}>
            {st('calendar.retry')}
          </button>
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
            onFiles={choose}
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
