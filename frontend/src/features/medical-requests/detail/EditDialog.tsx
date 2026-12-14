import { useEffect, useRef, useState } from 'react'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { PillRadioGroup } from '../../../components/form/PillRadioGroup.tsx'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { TextField } from '../../../components/form/TextField.tsx'
import { TextareaWithCounter } from '../../../components/form/TextareaWithCounter.tsx'
import { t } from '../../../i18n/i18n.ts'
import { formatDeployment } from '../create/format.ts'
import { localToday } from '../create/steps/RequestDetailsStep/requestDetailsSchema.ts'
import { ApiProblem, describeProblem } from '../services/http.ts'
import { apiLookupService, type LookupService } from '../services/lookupService.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import {
  FieldKey,
  Limits,
  MEDICAL_REQUEST_PRIORITIES,
  type DeploymentOption,
  type LookupOption,
  type MedicalRequestPriority,
} from '../types/medicalRequest.ts'
import type { EditableDetails, EditedField } from '../types/requestDetail.ts'
import { dt } from './detailText.ts'

type EditDialogProps = {
  requestId: number
  requestNumber: string
  service: RequestDetailService
  /** The Step 1 lists; defaults to the real API. */
  lookups?: Pick<LookupService, 'requestingUnits' | 'deployments'>
  onClose: () => void
  /** Saved (or this attempt replayed an earlier answer); empty when nothing changed. */
  onEdited: (changedFields: EditedField[]) => void
  /** The request is no longer editable: the page reloads it, and the dialog stays open with a message. */
  onChanged: () => void
  /** Opens Create Medical Request, for what can't be edited here (E3). */
  onCreateRequest?: () => void
}

type Loaded = { details: EditableDetails; units: LookupOption[]; deployments: DeploymentOption[] }

type LoadState = { kind: 'loading' } | { kind: 'loaded'; value: Loaded } | { kind: 'error'; message: string; retry: boolean }

type Values = { priority: MedicalRequestPriority; targetCompletionDate: string; requestingUnitId: string; deploymentId: string; remarks: string }

type FieldErrors = Partial<Record<EditedField, string>>

const FIELDS: readonly EditedField[] = ['priority', 'targetCompletionDate', 'requestingUnitId', 'deploymentId', 'remarks']

function text(key: string, options?: Record<string, unknown>): string {
  return dt(`editRequest.${key}`, options)
}

function create(key: string, options?: Record<string, unknown>): string {
  return t(`medicalRequests.create.${key}`, options)
}

/** The form's starting values: a unit or assignment that can't be chosen any more starts empty, with a hint. */
function startingValues({ details, units, deployments }: Loaded): Values {
  const unitListed = units.some((unit) => unit.id === details.requestingUnitId)
  const deploymentListed = details.deploymentId === null || deployments.some((deployment) => deployment.id === details.deploymentId)
  return {
    priority: details.priority,
    targetCompletionDate: details.targetCompletionDate,
    requestingUnitId: unitListed ? String(details.requestingUnitId) : '',
    deploymentId: deploymentListed && details.deploymentId !== null ? String(details.deploymentId) : '',
    remarks: details.remarks ?? '',
  }
}

/** The Step 1 rules for these five fields, with Step 1's messages (E4); the API checks them again. */
function validate(values: Values, today: string): FieldErrors {
  const errors: FieldErrors = {}
  if (values.requestingUnitId === '') {
    errors.requestingUnitId = create('validation.requestingUnitId')
  }
  if (!/^\d{4}-\d{2}-\d{2}$/.test(values.targetCompletionDate)) {
    errors.targetCompletionDate = create('validation.targetCompletionDate')
  } else if (values.targetCompletionDate < today) {
    errors.targetCompletionDate = create('validation.targetDateInPast')
  }
  if (values.remarks.trim().length > Limits.Remarks) {
    errors.remarks = create('validation.tooLong', { max: Limits.Remarks })
  }
  return errors
}

type Outcome = {
  message: string | null
  fieldErrors: FieldErrors
  /** No answer came back: the next attempt reuses the key, so the server answers the first result if it arrived. */
  keepKey: boolean
  /** No longer editable (decided or closed): reload the page. */
  changed: boolean
  /** A stale version: load the details again, so the next attempt starts from what is saved. */
  reloadDetails: boolean
}

function classify(error: unknown): Outcome {
  const outcome = (message: string | null, more: Partial<Outcome> = {}): Outcome => ({
    message,
    fieldErrors: {},
    keepKey: false,
    changed: false,
    reloadDetails: false,
    ...more,
  })
  if (!(error instanceof ApiProblem)) {
    return outcome(text('problems.noAnswer', { message: describeProblem(error) }), { keepKey: true })
  }
  switch (error.kind) {
    case 'validation': {
      const fieldErrors: FieldErrors = {}
      for (const field of FIELDS) {
        const message = error.fieldErrors[field]?.[0]
        if (message) {
          fieldErrors[field] = message
        }
      }
      return Object.keys(fieldErrors).length > 0 ? outcome(null, { fieldErrors }) : outcome(text('problems.failed', { message: error.message }))
    }
    case 'forbidden':
      return outcome(text('problems.forbidden'))
    case 'not-found':
      return outcome(text('problems.notFound'))
    case 'conflict':
      if (error.code === 'request-closed') {
        return outcome(text('problems.closed'), { changed: true })
      }
      if (error.code === 'wrong-status') {
        return outcome(text('problems.decided'), { changed: true })
      }
      // stale-version, or the key used for something else: start again from what is saved.
      return outcome(text('problems.changed'), { changed: true, reloadDetails: true })
    default:
      return error.status >= 500
        ? outcome(text('problems.noAnswer', { message: error.message }), { keepKey: true })
        : outcome(text('problems.failed', { message: error.message }))
  }
}

/** Why the details couldn't be loaded; a request that can't be edited any more also reloads the page. */
function loadProblem(error: unknown): { message: string; retry: boolean; changed: boolean } {
  if (error instanceof ApiProblem) {
    switch (error.kind) {
      case 'forbidden':
        return { message: text('problems.forbidden'), retry: false, changed: false }
      case 'not-found':
        return { message: text('problems.notFound'), retry: false, changed: false }
      case 'conflict':
        return { message: text(error.code === 'request-closed' ? 'problems.closed' : 'problems.decided'), retry: false, changed: true }
    }
  }
  return { message: text('loadFailed', { message: describeProblem(error) }), retry: true, changed: false }
}

/**
 * Edit Request (medical-request-actions.md, E1–E5): the five Step 1 details of a request pending approval, prefilled
 * from GET .../details, with Step 1's lists and rules. What decides the rest of the request can't be changed here; the
 * dialog says so and offers Create Request. One Idempotency-Key per attempt, reused when the last attempt got no answer.
 */
export function EditDialog({
  requestId,
  requestNumber,
  service,
  lookups = apiLookupService,
  onClose,
  onEdited,
  onChanged,
  onCreateRequest,
}: EditDialogProps) {
  const [load, setLoad] = useState<LoadState>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [values, setValues] = useState<Values | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<FieldErrors>({})
  const running = useRef(false)
  const pendingKey = useRef<string | null>(null)
  const today = localToday()

  useEffect(() => {
    const controller = new AbortController()
    const { signal } = controller
    service
      .editableDetails(requestId, signal)
      .then(async (details) => {
        const [units, deployments] = await Promise.all([lookups.requestingUnits(signal), lookups.deployments(details.crewMemberId, signal)])
        return { details, units, deployments }
      })
      .then(
        (value) => {
          setLoad({ kind: 'loaded', value })
          setValues(startingValues(value))
        },
        (problem: unknown) => {
          if (signal.aborted) {
            return
          }
          const { message, retry, changed } = loadProblem(problem)
          setLoad({ kind: 'error', message, retry })
          if (changed) {
            onChanged()
          }
        },
      )
    return () => controller.abort()
    // onChanged is the page's reload; a new function each render must not load the details again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [requestId, service, lookups, attempt])

  const loaded = load.kind === 'loaded' ? load.value : null

  const set = <K extends keyof Values>(key: K, value: Values[K]) => {
    setValues((current) => (current ? { ...current, [key]: value } : current))
    setFieldErrors((current) => ({ ...current, [key]: undefined }))
  }

  const submit = async () => {
    if (running.current || !loaded || !values) {
      return
    }
    const errors = validate(values, today)
    if (Object.keys(errors).length > 0) {
      setFieldErrors(errors)
      return
    }
    running.current = true
    const key = pendingKey.current ?? crypto.randomUUID()
    pendingKey.current = key
    setBusy(true)
    setError(null)
    setFieldErrors({})
    const remarks = values.remarks.trim()
    try {
      const result = await service.editDetails(
        requestId,
        {
          version: loaded.details.version,
          priority: values.priority,
          targetCompletionDate: values.targetCompletionDate,
          requestingUnitId: Number(values.requestingUnitId),
          deploymentId: values.deploymentId === '' ? null : Number(values.deploymentId),
          remarks: remarks === '' ? null : remarks,
        },
        key,
      )
      pendingKey.current = null
      onEdited(result.changedFields)
    } catch (problem: unknown) {
      const outcome = classify(problem)
      if (!outcome.keepKey) {
        pendingKey.current = null
      }
      setError(outcome.message)
      setFieldErrors(outcome.fieldErrors)
      if (outcome.changed) {
        onChanged()
      }
      if (outcome.reloadDetails) {
        setAttempt((a) => a + 1)
      }
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  const unitGone = loaded !== null && !loaded.units.some((unit) => unit.id === loaded.details.requestingUnitId)
  const deploymentGone =
    loaded !== null && loaded.details.deploymentId !== null && !loaded.deployments.some((deployment) => deployment.id === loaded.details.deploymentId)

  return (
    <FormDialog
      title={text('title', { number: requestNumber })}
      description={<p>{text('description')}</p>}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={text('submit')}
      busyLabel={text('busy')}
      cancelLabel={text('cancel')}
      busy={busy}
      error={error ?? (load.kind === 'error' ? load.message : null)}
      size="wide"
      submitDisabled={!loaded || !values}
    >
      <InfoCallout tone="info" title={text('fixedTitle')}>
        <p>{text('fixed')}</p>
        {onCreateRequest ? (
          <button type="button" className="button button--small" onClick={onCreateRequest}>
            {text('createRequest')}
          </button>
        ) : null}
      </InfoCallout>

      {load.kind === 'loading' ? (
        <p role="status">{text('loading')}</p>
      ) : load.kind === 'error' ? (
        load.retry ? (
          <button
            type="button"
            className="button button--small"
            onClick={() => {
              setLoad({ kind: 'loading' })
              setAttempt((a) => a + 1)
            }}
          >
            {text('retry')}
          </button>
        ) : null
      ) : values && loaded ? (
        <>
          <PillRadioGroup<MedicalRequestPriority>
            name={`edit-${FieldKey.Priority}`}
            label={create('details.priority.label')}
            options={MEDICAL_REQUEST_PRIORITIES.map((priority) => ({ value: priority, label: create(`details.priority.${priority}`) }))}
            value={values.priority}
            onChange={(priority) => set('priority', priority)}
            required
            requiredText={create('details.requiredText')}
            error={fieldErrors.priority}
            disabled={busy}
          />
          <TextField
            id={`edit-${FieldKey.TargetCompletionDate}`}
            type="date"
            label={create('details.targetDate.label')}
            hint={create('details.targetDate.hint')}
            value={values.targetCompletionDate}
            onChange={(date) => set('targetCompletionDate', date)}
            min={today}
            required
            requiredText={create('details.requiredText')}
            error={fieldErrors.targetCompletionDate}
            disabled={busy}
          />
          <SelectField
            id={`edit-${FieldKey.RequestingUnitId}`}
            label={create('details.requestingUnit.label')}
            placeholder={create('details.requestingUnit.placeholder')}
            options={loaded.units.map((unit) => ({ value: String(unit.id), label: unit.name }))}
            value={values.requestingUnitId}
            onChange={(value) => set('requestingUnitId', value)}
            required
            requiredText={create('details.requiredText')}
            hint={unitGone ? text('unitUnavailable') : undefined}
            error={fieldErrors.requestingUnitId}
            disabled={busy}
          />
          <SelectField
            id={`edit-${FieldKey.DeploymentId}`}
            label={create('details.deployment.label')}
            placeholder={create('details.deployment.placeholder')}
            options={loaded.deployments.map((deployment) => ({ value: String(deployment.id), label: formatDeployment(deployment) }))}
            value={values.deploymentId}
            onChange={(value) => set('deploymentId', value)}
            hint={deploymentGone ? text('deploymentUnavailable') : loaded.deployments.length === 0 ? text('noDeployments') : undefined}
            error={fieldErrors.deploymentId}
            disabled={busy}
          />
          <TextareaWithCounter
            id={`edit-${FieldKey.Remarks}`}
            label={create('details.remarks.label')}
            placeholder={create('details.remarks.placeholder')}
            value={values.remarks}
            onChange={(remarks) => set('remarks', remarks)}
            maxLength={Limits.Remarks}
            error={fieldErrors.remarks}
            disabled={busy}
            formatCount={(used, max) => create('details.remarks.count', { used, max })}
            formatRemaining={(left) => create('details.remarks.remaining', { count: left })}
          />
        </>
      ) : null}
    </FormDialog>
  )
}
