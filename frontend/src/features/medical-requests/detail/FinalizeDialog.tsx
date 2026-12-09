import { useEffect, useId, useRef, useState } from 'react'
import { Upload } from 'lucide-react'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { ChecklistGate, type GateRequirement } from '../../../components/feedback/ChecklistGate.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../components/form/TextareaWithCounter.tsx'
import { KeyValueList } from '../../../components/layout/KeyValueCard.tsx'
import { formatDate } from '../create/format.ts'
import { describeProblem } from '../services/http.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import { clearanceLabel, finalStatusLabel, finalStatusOf, finalStatusTone, medicalResultLabel } from '../statusConfig.ts'
import type { IsoDate } from '../types/medicalRequest.ts'
import type { DecisionResult, FinalizeOptions, ResultsOutcome } from '../types/requestDetail.ts'
import { dt } from './detailText.ts'
import { classifyCommandProblem, st, withoutFields } from './scheduleDialogShared.ts'

type FinalizeDialogProps = {
  requestId: number
  requestNumber: string
  version: number
  crewName: string
  /** The frame's outcome: sent only to viewers who may see it, and the dialog is only offered to them (F8). */
  outcome: ResultsOutcome | undefined
  /** From the Results & Clearance card, when cleared. */
  validUntil: IsoDate | null
  service: RequestDetailService
  /**
   * Opens Upload Document for a missing final document of this type. The page closes this dialog meanwhile and
   * opens it again afterwards, so the checklist is read again. Left out without upload-documents.
   */
  onUpload?: (documentTypeCode: string) => void
  onClose: () => void
  onFinalized: (result: DecisionResult, receivingTeam: string) => void
  onChanged: () => void
}

type Load<T> = { kind: 'loading' } | { kind: 'loaded'; value: T } | { kind: 'error'; message: string }

function ft(key: string, options?: Record<string, unknown>): string {
  return dt(`finalize.${key}`, options)
}

/**
 * Finalize & Release to Deployment (section 13, F4, F9): a read-only summary, the required final documents as a
 * ChecklistGate (missing ones block finalizing and offer an upload), an optional closing note, and for Not Cleared a
 * required disposition reason. No medical details are typed. Same key rules as the other dialogs: after no answer the
 * next attempt reuses the key, so the request is never finalized twice.
 */
export function FinalizeDialog({
  requestId,
  requestNumber,
  version,
  crewName,
  outcome,
  validUntil,
  service,
  onUpload,
  onClose,
  onFinalized,
  onChanged,
}: FinalizeDialogProps) {
  const summaryId = useId()
  const [options, setOptions] = useState<Load<FinalizeOptions>>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [note, setNote] = useState('')
  const [disposition, setDisposition] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const running = useRef(false)
  const pendingKey = useRef<string | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    service.finalizeOptions(requestId, controller.signal).then(
      (value) => setOptions({ kind: 'loaded', value }),
      (problem: unknown) => {
        if (!controller.signal.aborted) {
          setOptions({ kind: 'error', message: describeProblem(problem) })
        }
      },
    )
    return () => controller.abort()
  }, [requestId, service, attempt])

  const loaded = options.kind === 'loaded' ? options.value : null
  const finalStatus = outcome ? finalStatusOf(outcome.clearance) : null
  const ready = loaded !== null && loaded.requirements.every((requirement) => requirement.met)
  const clear = (...fields: string[]) => setFieldErrors((errors) => withoutFields(errors, ...fields))

  const requirements: GateRequirement[] = (loaded?.requirements ?? []).map((requirement) => ({
    id: requirement.documentType.code,
    label: requirement.documentType.name,
    met: requirement.met,
    detail: requirement.met ? ft('requirementMet') : ft('requirementMissing'),
    fix: onUpload ? (
      <button
        type="button"
        className="button button--small"
        onClick={() => onUpload(requirement.documentType.code)}
        disabled={busy}
        aria-label={ft('uploadFor', { type: requirement.documentType.name })}
      >
        <Upload size={14} aria-hidden="true" />
        {ft('upload')}
      </button>
    ) : undefined,
  }))

  const submit = async () => {
    if (running.current || !loaded || !ready) {
      return
    }
    if (loaded.dispositionRequired && disposition === '') {
      setFieldErrors({ dispositionCode: ft('dispositionRequired') })
      setError(ft('fixErrors'))
      return
    }

    running.current = true
    const key = pendingKey.current ?? crypto.randomUUID()
    pendingKey.current = key
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      const result = await service.finalize(
        requestId,
        {
          version,
          closingNote: note.trim() === '' ? null : note.trim(),
          dispositionCode: loaded.dispositionRequired ? disposition : null,
        },
        key,
      )
      pendingKey.current = null
      onFinalized(result, loaded.receivingTeam)
    } catch (problem: unknown) {
      const outcomeOfProblem = classifyCommandProblem(problem, ['dispositionCode', 'closingNote'])
      if (!outcomeOfProblem.keepKey) {
        pendingKey.current = null
      }
      setError(outcomeOfProblem.message)
      setFieldErrors(outcomeOfProblem.fieldErrors)
      if (outcomeOfProblem.changed) {
        // A document missing after all, or the request changed: read the checklist and the page again.
        setAttempt((n) => n + 1)
        onChanged()
      }
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  return (
    <FormDialog
      title={ft('title', { number: requestNumber })}
      description={<p>{ft('description')}</p>}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={ft('submit')}
      busyLabel={ft('busy')}
      cancelLabel={st('cancel')}
      busy={busy}
      error={error}
      size="wide"
      submitDisabled={!ready}
      submitDescribedBy={loaded ? summaryId : undefined}
    >
      {options.kind === 'loading' ? (
        <p className="request-detail__status" role="status">
          {ft('loading')}
        </p>
      ) : options.kind === 'error' ? (
        <div className="results-form__problem" role="alert">
          <p>{ft('loadFailed', { message: options.message })}</p>
          <button type="button" className="button button--small" onClick={() => setAttempt((n) => n + 1)}>
            {ft('retry')}
          </button>
        </div>
      ) : loaded ? (
        <div className="results-form">
          <section className="results-form__section" aria-labelledby={`${summaryId}-summary`}>
            <h3 id={`${summaryId}-summary`} className="finalize-dialog__heading">
              {ft('summary')}
            </h3>
            <KeyValueList
              rows={[
                { id: 'crew', label: ft('crew'), value: crewName },
                {
                  id: 'outcome',
                  label: ft('outcome'),
                  value: outcome ? `${medicalResultLabel(outcome.medicalResult)} · ${clearanceLabel(outcome.clearance)}` : null,
                },
                {
                  id: 'final-status',
                  label: ft('finalStatus'),
                  value: finalStatus ? <StatusBadge label={finalStatusLabel(finalStatus)} tone={finalStatusTone(finalStatus)} /> : null,
                },
                ...(validUntil ? [{ id: 'valid-until', label: ft('validUntil'), value: formatDate(validUntil) }] : []),
                { id: 'receiving-team', label: ft('receivingTeam'), value: loaded.receivingTeam },
              ]}
            />
          </section>

          <section className="results-form__section" aria-labelledby={`${summaryId}-documents`}>
            <h3 id={`${summaryId}-documents`} className="finalize-dialog__heading">
              {ft('documents')}
            </h3>
            {requirements.length === 0 ? (
              <p className="request-overview__empty">{ft('noRequirements')}</p>
            ) : null}
            <ChecklistGate
              requirements={requirements}
              statusText={{ met: ft('met'), missing: ft('missing') }}
              summary={(missing) => (missing === 0 ? ft('ready') : ft('blocked', { count: missing }))}
              label={ft('documents')}
              summaryId={summaryId}
            />
          </section>

          {loaded.dispositionRequired ? (
            <SelectField
              label={ft('disposition')}
              name="dispositionCode"
              options={loaded.dispositionReasons.map((reason) => ({ value: reason.code, label: reason.name }))}
              placeholder={ft('dispositionPlaceholder')}
              value={disposition}
              onChange={(value) => {
                setDisposition(value)
                clear('dispositionCode')
              }}
              required
              requiredText={st('required')}
              hint={ft('dispositionHint')}
              error={fieldErrors.dispositionCode}
              disabled={busy}
            />
          ) : null}

          <TextareaWithCounter
            label={ft('closingNote')}
            name="closingNote"
            value={note}
            onChange={(value) => {
              setNote(value)
              clear('closingNote')
            }}
            maxLength={loaded.closingNoteMaxLength}
            rows={3}
            hint={ft('closingNoteHint')}
            error={fieldErrors.closingNote}
            disabled={busy}
            formatCount={(used, max) => st('count', { used, max })}
            formatRemaining={(count) => st('remaining', { count })}
          />

          <InfoCallout tone="warning">
            <p>{ft('readOnly', { team: loaded.receivingTeam })}</p>
          </InfoCallout>
        </div>
      ) : null}
    </FormDialog>
  )
}
