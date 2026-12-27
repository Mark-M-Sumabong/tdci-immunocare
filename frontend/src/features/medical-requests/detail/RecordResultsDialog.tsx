import { useEffect, useRef, useState } from 'react'
import { Upload } from 'lucide-react'
import { FileDropZone } from '../../../components/files/FileDropZone.tsx'
import { formatFileSize } from '../../../components/files/fileSize.ts'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../components/form/TextareaWithCounter.tsx'
import { TextField } from '../../../components/form/TextField.tsx'
import { fromZonedInputValue, toZonedInputValue } from '../../../utils/zonedDateTime.ts'
import { formatDate, formatMoment } from '../create/format.ts'
import { describeProblem } from '../services/http.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import { clearanceLabel, medicalResultLabel, resultStatusLabel } from '../statusConfig.ts'
import { AttachmentLimits } from '../types/medicalRequest.ts'
import {
  MEDICAL_RESULTS,
  clearanceHasValidity,
  type CorrectionOptions,
  type DecisionResult,
  type MedicalClearance,
  type MedicalResult,
  type ReadableStageDocument,
  type RequestDocumentType,
  type ResultOptions,
  type ResultStatus,
} from '../types/requestDetail.ts'
import { dt } from './detailText.ts'
import { clinicZone, nowInZone } from './examinationShared.ts'
import { correctedFields, rebasedForm, recordedForm, testsOf, type ResultsForm, type ResultsRow } from './resultsForm.ts'
import { classifyCommandProblem, st, withoutFields } from './scheduleDialogShared.ts'

/** The document types the results need (R12), as StandardDocumentTypes names them. */
const REPORT_CODE = 'MEDICAL_EXAM_REPORT'
const CERTIFICATE_CODE = 'MEDICAL_CLEARANCE_CERTIFICATE'

const RESULT_STATUSES: readonly ResultStatus[] = ['Cleared', 'Flagged']

type RecordResultsDialogProps = {
  requestId: number
  requestNumber: string
  /** The request's documents the viewer can open, from the Overview: the final documents are chosen from them. */
  documents: ReadableStageDocument[]
  /** How many of the request's documents the viewer can't open (M6): they can't be chosen. */
  restrictedDocuments: number
  /**
   * The viewer may upload documents (the frame's `upload-document`): the dialog then offers an upload, and checks the
   * chosen types itself. Without it the server alone checks the types.
   */
  canUpload: boolean
  service: RequestDetailService
  onClose: () => void
  onSaved: (result: DecisionResult) => void
  onChanged: () => void
} & (
  | {
      mode: 'record'
      version: number
      /** When the crew member was checked in: the results aren't released before it. */
      checkedInAt: string | null
      timeZoneId: string | null
    }
  /** Correct Results (R7): the version, the check-in and the zone come with the recorded values. */
  | { mode: 'correct' }
)

type Load<T> = { kind: 'loading' } | { kind: 'loaded'; value: T } | { kind: 'error'; message: string } | { kind: 'unavailable' }

function rt(key: string, options?: Record<string, unknown>): string {
  return dt(`results.${key}`, options)
}

/** `date` plus `months`, as .NET's AddMonths does it: the 31st becomes the month's last day. */
function addMonths(date: string, months: number): string {
  const [year, month, day] = date.split('-').map(Number)
  const target = new Date(Date.UTC(year, month - 1 + months, 1))
  const lastDay = new Date(Date.UTC(target.getUTCFullYear(), target.getUTCMonth() + 1, 0)).getUTCDate()
  target.setUTCDate(Math.min(day, lastDay))
  return target.toISOString().slice(0, 10)
}

/**
 * Record Results & Clearance (section 12, R4, R5, R12): each completed test's coded result, the overall medical
 * result and clearance, the release time on the clinic's clock, Valid Until within the purpose's rule, and the final
 * documents, chosen from the request or uploaded here. No free text except the restriction summary for Fit with
 * Restrictions. The evaluation takes the medical result; Waived and Not Required tests take none. Same key rules as
 * the other dialogs: after no answer the next attempt reuses the key, so the results are never recorded twice.
 *
 * Correct Results (R7) is the same form, opened with the recorded values: it needs a reason and sends only what
 * changed. When someone else changed the results meanwhile, it loads them again and keeps the user's own changes.
 */
export function RecordResultsDialog(props: RecordResultsDialogProps) {
  const { requestId, requestNumber, documents, restrictedDocuments, canUpload, service, onClose, onSaved, onChanged } = props
  const correcting = props.mode === 'correct'
  // The recorded values a correction started from; null while recording, and until they are loaded.
  const [correction, setCorrection] = useState<CorrectionOptions | null>(null)
  const { version, checkedInAt, timeZoneId } = props.mode === 'record' ? props : (correction ?? { version: 0, checkedInAt: null, timeZoneId: null })
  const zone = clinicZone(timeZoneId)
  const earliest = checkedInAt ? (toZonedInputValue(checkedInAt, zone) ?? undefined) : undefined

  const [options, setOptions] = useState<Load<ResultOptions>>({ kind: 'loading' })
  // The types need upload-documents (the upload dialog's lookup); without it they are left out.
  const [types, setTypes] = useState<Load<RequestDocumentType[]>>(canUpload ? { kind: 'loading' } : { kind: 'unavailable' })
  const [attempt, setAttempt] = useState(0)
  const [form, setForm] = useState<ResultsForm>(() => ({
    rows: {},
    medicalResult: '',
    clearance: '',
    summary: '',
    releasedAt: nowInZone(zone),
    validUntil: '',
    documentIds: [],
  }))
  const { rows, medicalResult, clearance, summary, releasedAt, validUntil, documentIds: chosen } = form
  const change = (values: Partial<ResultsForm>) => setForm((current) => ({ ...current, ...values }))
  const [reasonCode, setReasonCode] = useState('')
  // Valid Until follows the release date and the rule until the user changes it. A recorded one never moves by itself.
  const validEdited = useRef(false)
  const corrected = useRef<CorrectionOptions | null>(null)
  const [available, setAvailable] = useState<ReadableStageDocument[]>(documents)
  const [uploadTypeId, setUploadTypeId] = useState('')
  const [uploadFile, setUploadFile] = useState<File | null>(null)
  const [uploading, setUploading] = useState(false)
  const uploaded = useRef(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const running = useRef(false)
  const pendingKey = useRef<string | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    const failed = (set: (state: Load<never>) => void) => (problem: unknown) => {
      if (!controller.signal.aborted) {
        set({ kind: 'error', message: describeProblem(problem) })
      }
    }
    if (correcting) {
      service.correctionOptions(requestId, controller.signal).then((value) => {
        const before = corrected.current
        const valueZone = clinicZone(value.timeZoneId)
        corrected.current = value
        validEdited.current = validEdited.current || Boolean(value.recorded.validUntil)
        setCorrection(value)
        setOptions({ kind: 'loaded', value: value.options })
        setForm((current) => (before ? rebasedForm(current, before, value, valueZone) : recordedForm(value, valueZone)))
      }, failed(setOptions))
    } else {
      service.resultOptions(requestId, controller.signal).then((value) => {
        setOptions({ kind: 'loaded', value })
        setForm((current) => ({
          ...current,
          rows: Object.fromEntries(
            testsOf(value, null).map((test): [number, ResultsRow] => [test.id, current.rows[test.id] ?? { resultCode: '', resultStatus: '' }]),
          ),
        }))
      }, failed(setOptions))
    }
    if (canUpload) {
      service.documentTypes(requestId, controller.signal).then((value) => {
        setTypes({ kind: 'loaded', value })
        const report = value.find((type) => type.code === REPORT_CODE)
        setUploadTypeId((current) => (current === '' && report ? String(report.id) : current))
      }, failed(setTypes))
    }
    return () => controller.abort()
  }, [requestId, service, canUpload, correcting, attempt])

  const loaded = options.kind === 'loaded' ? options.value : null
  const tests = loaded ? testsOf(loaded, correction) : []
  const allowedClearances: MedicalClearance[] = loaded && medicalResult ? (loaded.clearances[medicalResult] ?? []) : []
  const needsValidity = clearance !== '' && clearanceHasValidity(clearance)
  const releasedDate = releasedAt.slice(0, 10)
  const maxValid = loaded && releasedDate ? addMonths(releasedDate, loaded.validity.maxMonths) : undefined
  const summaryMax = loaded?.restrictionSummaryMaxLength ?? 500

  // A document's type code, by the type names this request takes (the Overview lists names only).
  const codeOf = (document: { documentType: string }) =>
    types.kind === 'loaded' ? types.value.find((type) => type.name === document.documentType)?.code : undefined

  const clear = (...fields: string[]) => setFieldErrors((errors) => withoutFields(errors, ...fields))

  const defaultValidUntil = (released: string) => (loaded && released ? addMonths(released.slice(0, 10), loaded.validity.defaultMonths) : '')

  const chooseResult = (value: MedicalResult | '') => {
    change({ medicalResult: value })
    const allowed = loaded && value ? (loaded.clearances[value] ?? []) : []
    // One allowed clearance (Fit to Work, Unfit, Pending): chosen for the user.
    const next = allowed.length === 1 ? allowed[0] : allowed.includes(clearance as MedicalClearance) ? clearance : ''
    chooseClearance(next)
    clear('medicalResult', 'restrictionSummary')
  }

  const chooseClearance = (value: MedicalClearance | '') => {
    change({ clearance: value })
    if (value !== '' && clearanceHasValidity(value) && !validEdited.current) {
      change({ validUntil: defaultValidUntil(releasedAt) })
    }
    clear('clearance', 'validUntil', 'documentIds')
  }

  const changeReleased = (value: string) => {
    change({ releasedAt: value })
    if (!validEdited.current && needsValidity) {
      change({ validUntil: defaultValidUntil(value) })
    }
    clear('releasedAt', 'validUntil')
  }

  const changeRow = (id: number, values: Partial<ResultsRow>) => {
    setForm((current) => ({ ...current, rows: { ...current.rows, [id]: { ...current.rows[id], ...values } } }))
    clear(`${id}.resultCode`, `${id}.resultStatus`)
  }

  const toggle = (id: number) => {
    setForm((current) => ({
      ...current,
      documentIds: current.documentIds.includes(id) ? current.documentIds.filter((other) => other !== id) : [...current.documentIds, id],
    }))
    clear('documentIds')
  }

  const upload = async () => {
    if (uploading || !uploadFile) {
      setFieldErrors((errors) => ({ ...errors, file: errors.file ?? st('upload.fileRequired') }))
      return
    }
    if (uploadTypeId === '') {
      setFieldErrors((errors) => ({ ...errors, documentTypeId: st('upload.typeRequired') }))
      return
    }
    setUploading(true)
    setError(null)
    clear('file', 'documentTypeId')
    try {
      const document = await service.uploadDocument(requestId, uploadFile, Number(uploadTypeId))
      uploaded.current = true
      setAvailable((current) => [...current, { ...document, restricted: false }])
      setForm((current) => ({ ...current, documentIds: [...current.documentIds, document.id] }))
      setUploadFile(null)
      clear('documentIds')
    } catch (problem: unknown) {
      const outcome = classifyCommandProblem(problem, ['file', 'documentTypeId'])
      setError(outcome.keepKey ? st('upload.noAnswer', { message: describeProblem(problem) }) : outcome.message)
      setFieldErrors((errors) => ({ ...errors, ...outcome.fieldErrors }))
    } finally {
      setUploading(false)
    }
  }

  const close = () => {
    // A document uploaded here is on the request even if the results aren't recorded: show it on the page.
    if (uploaded.current) {
      onChanged()
    }
    onClose()
  }

  const validate = (): Record<string, string> => {
    const errors: Record<string, string> = {}
    for (const test of tests) {
      const row = rows[test.id]
      if (!row?.resultCode) {
        errors[`${test.id}.resultCode`] = rt('resultRequired')
      } else if (!row.resultStatus) {
        errors[`${test.id}.resultStatus`] = rt('statusRequired')
      }
    }
    if (medicalResult === '') {
      errors.medicalResult = rt('medicalResultRequired')
    }
    if (clearance === '' || !allowedClearances.includes(clearance)) {
      errors.clearance = rt('clearanceRequired')
    }
    if (medicalResult === 'FitWithRestrictions' && summary.trim() === '') {
      errors.restrictionSummary = rt('restrictionsRequired')
    }
    const now = nowInZone(zone)
    if (releasedAt === '') {
      errors.releasedAt = rt('releasedRequired')
    } else if (releasedAt > now) {
      errors.releasedAt = rt('releasedFuture')
    } else if (earliest && releasedAt < earliest) {
      errors.releasedAt = rt('releasedBeforeCheckIn', { time: formatMoment(checkedInAt!) })
    }
    if (needsValidity) {
      if (validUntil === '') {
        errors.validUntil = rt('validUntilRequired')
      } else if (releasedDate && validUntil < releasedDate) {
        errors.validUntil = rt('validUntilBeforeRelease')
      } else if (maxValid && validUntil > maxValid) {
        errors.validUntil = rt('validUntilTooLate', { date: formatDate(maxValid) })
      }
    }
    const chosenCodes = available.filter((document) => chosen.includes(document.id)).map(codeOf)
    // A recorded final document that isn't listed here has no type to check: the server checks it.
    const typesKnown = types.kind === 'loaded' && chosenCodes.length === chosen.length
    if (chosen.length === 0 || (typesKnown && !chosenCodes.includes(REPORT_CODE))) {
      errors.documentIds = rt('reportRequired')
    } else if (needsValidity && typesKnown && !chosenCodes.includes(CERTIFICATE_CODE)) {
      errors.documentIds = rt('certificateRequired')
    }
    if (correcting && reasonCode === '') {
      errors.reasonCode = rt('correct.reasonRequired')
    }
    return errors
  }

  const submit = async () => {
    if (running.current || !loaded) {
      return
    }
    const errors = validate()
    const released = releasedAt ? fromZonedInputValue(releasedAt, zone) : null
    if (!errors.releasedAt && released === null) {
      errors.releasedAt = rt('releasedRequired')
    }
    if (Object.keys(errors).length > 0 || released === null || medicalResult === '' || clearance === '') {
      setFieldErrors(errors)
      setError(rt('fixErrors'))
      return
    }
    const changes = correction ? correctedFields(form, correction, zone, released) : null
    if (changes && Object.keys(changes).length === 0) {
      setFieldErrors({})
      setError(rt('correct.nothingChanged'))
      return
    }
    const procedures = changes
      ? (changes.procedures ?? [])
      : tests.map((test) => ({ id: test.id, resultCode: rows[test.id].resultCode, resultStatus: rows[test.id].resultStatus as ResultStatus }))

    running.current = true
    const key = pendingKey.current ?? crypto.randomUUID()
    pendingKey.current = key
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      const result = changes
        ? await service.correctResults(requestId, { version, reasonCode, ...changes }, key)
        : await service.recordResults(
            requestId,
            {
              version,
              procedures,
              medicalResult,
              clearance,
              restrictionSummary: medicalResult === 'FitWithRestrictions' ? summary.trim() : null,
              releasedAt: released,
              validUntil: needsValidity ? validUntil : null,
              documentIds: chosen,
            },
            key,
          )
      pendingKey.current = null
      onSaved(result)
    } catch (problem: unknown) {
      // The API keys a test's errors by its position in what was sent: procedures[0].resultCode, ...
      const fields = [
        'medicalResult',
        'clearance',
        'restrictionSummary',
        'releasedAt',
        'validUntil',
        'documentIds',
        'reasonCode',
        ...procedures.flatMap((_, index) => [`procedures[${index}].resultCode`, `procedures[${index}].resultStatus`]),
      ]
      const outcome = classifyCommandProblem(problem, fields)
      if (!outcome.keepKey) {
        pendingKey.current = null
      }
      setError(outcome.message)
      setFieldErrors(
        Object.fromEntries(
          Object.entries(outcome.fieldErrors).map(([field, message]) => {
            const match = /^procedures\[(\d+)\]\.(\w+)$/.exec(field)
            return [match ? `${procedures[Number(match[1])]?.id}.${match[2]}` : field, message]
          }),
        ),
      )
      if (outcome.changed) {
        onChanged()
        if (correcting) {
          // The recorded values may have changed too: load them, keeping the user's own changes.
          setAttempt((n) => n + 1)
        }
      }
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  const disabled = busy || uploading
  const problem = options.kind === 'error' ? options.message : null

  return (
    <FormDialog
      title={rt(correcting ? 'correct.title' : 'title', { number: requestNumber })}
      description={<p>{rt(correcting ? 'correct.description' : 'description')}</p>}
      onSubmit={() => void submit()}
      onClose={close}
      submitLabel={rt(correcting ? 'correct.submit' : 'submit')}
      busyLabel={rt(correcting ? 'correct.busy' : 'busy')}
      cancelLabel={st('cancel')}
      busy={busy}
      error={error}
      size="wide"
    >
      {options.kind === 'loading' ? (
        <p className="request-detail__status" role="status">
          {rt(correcting ? 'correct.loading' : 'loading')}
        </p>
      ) : problem ? (
        <div className="results-form__problem" role="alert">
          <p>{rt(correcting ? 'correct.loadFailed' : 'loadFailed', { message: problem })}</p>
          <button type="button" className="button button--small" onClick={() => setAttempt((n) => n + 1)}>
            {rt('retry')}
          </button>
        </div>
      ) : loaded ? (
        <div className="results-form">
          <fieldset className="results-form__section">
            <legend>{rt('tests')}</legend>
            {tests.length === 0 ? (
              <p className="request-overview__empty">{rt('noTests')}</p>
            ) : (
              <ul className="progress-form" aria-label={rt('testsLabel')}>
                {tests.map((test) => {
                  const row = rows[test.id] ?? { resultCode: '', resultStatus: '' }
                  return (
                    <li key={test.id} className="progress-form__item">
                      <div className="progress-form__head">
                        <span className="progress-form__name">{test.name}</span>
                      </div>
                      <div className="progress-form__fields">
                        <SelectField
                          label={rt('resultLabel', { name: test.name })}
                          name={`resultCode-${test.id}`}
                          options={test.codes.map((code) => ({ value: code.code, label: code.name }))}
                          placeholder={rt('resultPlaceholder')}
                          value={row.resultCode}
                          onChange={(value) => {
                            // The code suggests the status (R4); the recorder may change it.
                            const suggested = test.codes.find((code) => code.code === value)?.suggestedStatus ?? ''
                            changeRow(test.id, { resultCode: value, resultStatus: suggested })
                          }}
                          required
                          requiredText={st('required')}
                          error={fieldErrors[`${test.id}.resultCode`]}
                          disabled={disabled}
                        />
                        <SelectField
                          label={rt('statusLabel', { name: test.name })}
                          name={`resultStatus-${test.id}`}
                          options={RESULT_STATUSES.map((status) => ({ value: status, label: resultStatusLabel(status) }))}
                          placeholder={rt('statusPlaceholder')}
                          value={row.resultStatus}
                          onChange={(value) => changeRow(test.id, { resultStatus: value as ResultStatus })}
                          required
                          requiredText={st('required')}
                          error={fieldErrors[`${test.id}.resultStatus`]}
                          disabled={disabled || row.resultCode === ''}
                        />
                      </div>
                    </li>
                  )
                })}
              </ul>
            )}
            <p className="request-overview__empty">{rt('evaluationNote')}</p>
          </fieldset>

          <fieldset className="results-form__section">
            <legend>{rt('outcome')}</legend>
            <div className="results-form__grid">
              <SelectField
                label={rt('medicalResult')}
                name="medicalResult"
                options={MEDICAL_RESULTS.filter((result) => (loaded.clearances[result] ?? []).length > 0).map((result) => ({
                  value: result,
                  label: medicalResultLabel(result),
                }))}
                placeholder={rt('medicalResultPlaceholder')}
                value={medicalResult}
                onChange={(value) => chooseResult(value as MedicalResult | '')}
                required
                requiredText={st('required')}
                error={fieldErrors.medicalResult}
                disabled={disabled}
              />
              <SelectField
                label={rt('clearance')}
                name="clearance"
                options={allowedClearances.map((value) => ({ value, label: clearanceLabel(value) }))}
                placeholder={medicalResult === '' ? rt('clearanceFirst') : rt('clearancePlaceholder')}
                value={clearance}
                onChange={(value) => chooseClearance(value as MedicalClearance | '')}
                required
                requiredText={st('required')}
                error={fieldErrors.clearance}
                disabled={disabled || allowedClearances.length < 2}
              />
            </div>
            {medicalResult === 'FitWithRestrictions' ? (
              <TextareaWithCounter
                label={rt('restrictions')}
                name="restrictionSummary"
                value={summary}
                onChange={(value) => {
                  change({ summary: value })
                  clear('restrictionSummary')
                }}
                maxLength={summaryMax}
                rows={3}
                required
                requiredText={st('required')}
                hint={rt('restrictionsHint')}
                error={fieldErrors.restrictionSummary}
                disabled={disabled}
                formatCount={(used, max) => st('count', { used, max })}
                formatRemaining={(count) => st('remaining', { count })}
              />
            ) : null}
            <div className="results-form__grid">
              <TextField
                type="datetime-local"
                label={rt('releasedAt')}
                name="releasedAt"
                value={releasedAt}
                onChange={changeReleased}
                min={earliest}
                max={nowInZone(zone)}
                required
                requiredText={st('required')}
                hint={dt('examination.timeHint', { zone })}
                error={fieldErrors.releasedAt}
                disabled={disabled}
              />
              {needsValidity ? (
                <TextField
                  type="date"
                  label={rt('validUntil')}
                  name="validUntil"
                  value={validUntil}
                  onChange={(value) => {
                    validEdited.current = true
                    change({ validUntil: value })
                    clear('validUntil')
                  }}
                  min={releasedDate || undefined}
                  max={maxValid}
                  required
                  requiredText={st('required')}
                  hint={rt('validUntilHint', { defaultMonths: loaded.validity.defaultMonths, maxMonths: loaded.validity.maxMonths })}
                  error={fieldErrors.validUntil}
                  disabled={disabled}
                />
              ) : null}
            </div>
          </fieldset>

          <fieldset className="results-form__section" aria-describedby="results-documents-hint">
            <legend>{rt('documents')}</legend>
            <p id="results-documents-hint" className="request-overview__empty">
              {needsValidity ? rt('documentsHintCertificate') : rt('documentsHint')}
            </p>
            {available.length === 0 ? (
              <p className="request-overview__empty">{rt('noDocuments')}</p>
            ) : (
              <ul className="results-form__documents">
                {available.map((document) => (
                  <li key={document.id}>
                    <label className="results-form__document">
                      <input type="checkbox" checked={chosen.includes(document.id)} onChange={() => toggle(document.id)} disabled={disabled} />
                      <span>
                        <span className="results-form__document-name">{document.fileName}</span>
                        <span className="results-form__document-type">{document.documentType}</span>
                      </span>
                    </label>
                  </li>
                ))}
              </ul>
            )}
            {restrictedDocuments > 0 ? <p className="request-overview__empty">{rt('restrictedDocuments', { count: restrictedDocuments })}</p> : null}
            {fieldErrors.documentIds ? (
              <p className="field__error" role="alert">
                {fieldErrors.documentIds}
              </p>
            ) : null}

            {canUpload ? (
              <div className="results-form__upload">
                <p className="field__label">{rt('uploadTitle')}</p>
                <SelectField
                  label={st('upload.type')}
                  name="documentTypeId"
                  options={(types.kind === 'loaded' ? types.value : []).map((type) => ({ value: String(type.id), label: type.name }))}
                  placeholder={types.kind === 'loading' ? st('upload.typesLoading') : st('upload.typePlaceholder')}
                  value={uploadTypeId}
                  onChange={(value) => {
                    setUploadTypeId(value)
                    clear('documentTypeId')
                  }}
                  error={fieldErrors.documentTypeId ?? (types.kind === 'error' ? st('upload.typesFailed', { message: types.message }) : undefined)}
                  disabled={disabled || types.kind !== 'loaded'}
                />
                {types.kind === 'error' ? (
                  <button type="button" className="button button--small" onClick={() => setAttempt((n) => n + 1)}>
                    {rt('retry')}
                  </button>
                ) : null}
                <FileDropZone
                  prompt={st('upload.prompt')}
                  browseLabel={st('upload.browse')}
                  hint={st('upload.hint')}
                  accept={AttachmentLimits.Accept}
                  multiple={false}
                  disabled={disabled}
                  error={fieldErrors.file}
                  onFiles={(files) => {
                    const next = files[0]
                    if (!next) {
                      return
                    }
                    if (next.size > AttachmentLimits.MaxFileBytes) {
                      setUploadFile(null)
                      setFieldErrors((errors) => ({ ...errors, file: st('upload.fileTooLarge') }))
                      return
                    }
                    setUploadFile(next)
                    clear('file')
                  }}
                />
                {uploadFile ? (
                  <p className="schedule-dialog__chosen" aria-live="polite">
                    {st('upload.chosen', { name: uploadFile.name, size: formatFileSize(uploadFile.size) })}
                  </p>
                ) : null}
                <button type="button" className="button button--small" onClick={() => void upload()} disabled={disabled || !uploadFile}>
                  <Upload size={14} aria-hidden="true" />
                  {uploading ? st('upload.busy') : rt('uploadSubmit')}
                </button>
              </div>
            ) : null}
          </fieldset>

          {correction ? (
            <SelectField
              label={rt('correct.reason')}
              name="reasonCode"
              options={correction.reasons.map((reason) => ({ value: reason.code, label: reason.name }))}
              placeholder={rt('correct.reasonPlaceholder')}
              value={reasonCode}
              onChange={(value) => {
                setReasonCode(value)
                clear('reasonCode')
              }}
              required
              requiredText={st('required')}
              error={fieldErrors.reasonCode}
              disabled={disabled}
            />
          ) : null}

          <InfoCallout tone="info">
            <p>{rt(correcting ? 'correct.note' : 'sla')}</p>
          </InfoCallout>
        </div>
      ) : null}
    </FormDialog>
  )
}
