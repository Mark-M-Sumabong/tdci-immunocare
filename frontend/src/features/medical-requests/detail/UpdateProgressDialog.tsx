import { useEffect, useRef, useState } from 'react'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { TextField } from '../../../components/form/TextField.tsx'
import { fromZonedInputValue, toZonedInputValue } from '../../../utils/zonedDateTime.ts'
import { formatMoment } from '../create/format.ts'
import { describeProblem } from '../services/http.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import { procedureStatusLabel, procedureStatusTone } from '../statusConfig.ts'
import type {
  DecisionResult,
  ProcedureProgressInput,
  ProcedureStatus,
  ScheduledProcedure,
  SettableProcedureStatus,
  WaiveReason,
} from '../types/requestDetail.ts'
import { dt } from './detailText.ts'
import { clinicZone, et, nowInZone } from './examinationShared.ts'
import { classifyCommandProblem, st } from './scheduleDialogShared.ts'

type UpdateProgressDialogProps = {
  requestId: number
  requestNumber: string
  version: number
  /** Every procedure of the request, from the Overview's Examination Progress. */
  procedures: ScheduledProcedure[]
  /** When the crew member was checked in: no test is completed before it. */
  checkedInAt: string | null
  timeZoneId: string | null
  service: RequestDetailService
  onClose: () => void
  onUpdated: (result: DecisionResult) => void
  onChanged: () => void
}

/** One test as the form holds it. Times are datetime-local values on the clinic's clock. */
type Row = { status: ProcedureStatus; completedAt: string; reasonCode: string }

type ReasonsState = { kind: 'loading' } | { kind: 'loaded'; value: WaiveReason[] } | { kind: 'error'; message: string }

/** The statuses a test may be given (M4): Not Required only when conditional, Waived only when not. */
function statusesFor(procedure: ScheduledProcedure): SettableProcedureStatus[] {
  return ['Scheduled', 'InProgress', 'Completed', procedure.conditional ? 'NotRequired' : 'Waived']
}

/**
 * Update Progress (M4): every test's status as the clinic reports it. A completed test takes the time it was
 * completed (now when left as filled in), a waived one a reason from the list. No notes: results and findings stay in
 * the clinic's reports. Only the tests changed are sent; the Fit-to-Work Evaluation is recorded with the results, so
 * it is shown but not editable. Same key rules as the scheduling dialogs.
 */
export function UpdateProgressDialog({
  requestId,
  requestNumber,
  version,
  procedures,
  checkedInAt,
  timeZoneId,
  service,
  onClose,
  onUpdated,
  onChanged,
}: UpdateProgressDialogProps) {
  const zone = clinicZone(timeZoneId)
  const editable = procedures.filter((procedure) => procedure.kind !== 'Evaluation')
  const evaluations = procedures.filter((procedure) => procedure.kind === 'Evaluation')
  const earliest = checkedInAt ? (toZonedInputValue(checkedInAt, zone) ?? undefined) : undefined

  // As loaded: what a row is compared with to know whether it changed.
  const [original] = useState<Record<number, Row>>(() =>
    Object.fromEntries(
      editable.map((procedure) => [
        procedure.id,
        { status: procedure.status, completedAt: procedure.completedAt ? (toZonedInputValue(procedure.completedAt, zone) ?? '') : '', reasonCode: '' },
      ]),
    ),
  )
  const [rows, setRows] = useState<Record<number, Row>>(original)
  // The time filled in when a test was set to Completed here: left as it is, the server records its own "now".
  const filledIn = useRef<Record<number, string>>({})
  const [reasons, setReasons] = useState<ReasonsState>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const running = useRef(false)
  const pendingKey = useRef<string | null>(null)

  // The reasons, and the code of each waived test's current reason (the Overview gives its name).
  const [originalReasons, setOriginalReasons] = useState<Record<number, string>>({})
  useEffect(() => {
    const controller = new AbortController()
    service.waiveReasons(requestId, controller.signal).then(
      (value) => {
        setReasons({ kind: 'loaded', value })
        const codes = Object.fromEntries(
          procedures
            .filter((procedure) => procedure.status === 'Waived' && procedure.waiveReason)
            .map((procedure) => [procedure.id, value.find((reason) => reason.name === procedure.waiveReason)?.code ?? ''] as const),
        )
        setOriginalReasons(codes)
        setRows((current) =>
          Object.fromEntries(
            Object.entries(current).map(([id, row]) => [id, row.reasonCode === '' && codes[Number(id)] ? { ...row, reasonCode: codes[Number(id)] } : row]),
          ),
        )
      },
      (problem: unknown) => {
        if (!controller.signal.aborted) {
          setReasons({ kind: 'error', message: describeProblem(problem) })
        }
      },
    )
    return () => controller.abort()
  }, [requestId, service, procedures, attempt])

  const update = (id: number, change: Partial<Row>) => {
    setRows((current) => ({ ...current, [id]: { ...current[id], ...change } }))
    setFieldErrors((errors) => Object.fromEntries(Object.entries(errors).filter(([key]) => !key.startsWith(`${id}.`))))
  }

  const changeStatus = (procedure: ScheduledProcedure, status: ProcedureStatus) => {
    const row = rows[procedure.id]
    if (status === 'Completed' && row.completedAt === '') {
      const now = nowInZone(zone)
      filledIn.current[procedure.id] = now
      update(procedure.id, { status, completedAt: now })
    } else {
      update(procedure.id, { status })
    }
  }

  /** The tests to send: those whose status, completed time or waive reason changed. */
  const changes = (): { procedure: ScheduledProcedure; row: Row }[] =>
    editable
      .map((procedure) => ({ procedure, row: rows[procedure.id] }))
      .filter(({ procedure, row }) => {
        const before = original[procedure.id]
        return (
          row.status !== before.status ||
          (row.status === 'Completed' && row.completedAt !== before.completedAt) ||
          (row.status === 'Waived' && row.reasonCode !== (originalReasons[procedure.id] ?? ''))
        )
      })

  const submit = async () => {
    if (running.current) {
      return
    }
    const changed = changes()
    if (changed.length === 0) {
      setError(et('progress.nothingChanged'))
      return
    }
    const now = nowInZone(zone)
    const errors: Record<string, string> = {}
    const input: ProcedureProgressInput[] = []
    for (const { procedure, row } of changed) {
      if (row.status === 'Waived' && row.reasonCode === '') {
        errors[`${procedure.id}.reasonCode`] = et('progress.reasonRequired')
      }
      let completedAt: string | null = null
      if (row.status === 'Completed') {
        if (row.completedAt === '') {
          errors[`${procedure.id}.completedAt`] = et('progress.completedRequired')
        } else if (row.completedAt > now) {
          errors[`${procedure.id}.completedAt`] = et('progress.completedFuture')
        } else if (earliest && row.completedAt < earliest) {
          errors[`${procedure.id}.completedAt`] = et('progress.completedBeforeCheckIn', { time: formatMoment(checkedInAt!) })
        } else if (row.completedAt !== filledIn.current[procedure.id]) {
          completedAt = fromZonedInputValue(row.completedAt, zone)
          if (completedAt === null) {
            errors[`${procedure.id}.completedAt`] = et('progress.completedRequired')
          }
        }
      }
      input.push({
        id: procedure.id,
        status: row.status as SettableProcedureStatus,
        completedAt,
        reasonCode: row.status === 'Waived' ? row.reasonCode : null,
      })
    }
    if (Object.keys(errors).length > 0) {
      setFieldErrors(errors)
      setError(null)
      return
    }

    running.current = true
    const key = pendingKey.current ?? crypto.randomUUID()
    pendingKey.current = key
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      const result = await service.updateProgress(requestId, { version, procedures: input }, key)
      pendingKey.current = null
      onUpdated(result)
    } catch (problem: unknown) {
      // The API keys its field errors by the position in what was sent: procedures[0].status, ...
      const fields = input.flatMap((_, index) => ['status', 'completedAt', 'reasonCode'].map((field) => `procedures[${index}].${field}`))
      const outcome = classifyCommandProblem(problem, fields)
      if (!outcome.keepKey) {
        pendingKey.current = null
      }
      setError(outcome.message)
      setFieldErrors(
        Object.fromEntries(
          Object.entries(outcome.fieldErrors).map(([field, message]) => {
            const [, index, name] = /^procedures\[(\d+)\]\.(\w+)$/.exec(field) ?? []
            return [`${input[Number(index)]?.id}.${name}`, message]
          }),
        ),
      )
      if (outcome.changed) {
        onChanged()
      }
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  const reasonOptions = reasons.kind === 'loaded' ? reasons.value.map((reason) => ({ value: reason.code, label: reason.name })) : []

  return (
    <FormDialog
      title={et('progress.title', { number: requestNumber })}
      description={<p>{et('progress.description')}</p>}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={et('progress.submit')}
      busyLabel={et('progress.busy')}
      cancelLabel={st('cancel')}
      busy={busy}
      error={error}
      size="wide"
    >
      <ul className="progress-form" aria-label={et('progress.listLabel')}>
        {editable.map((procedure) => {
          const row = rows[procedure.id]
          const options = statusesFor(procedure).map((status) => ({ value: status, label: procedureStatusLabel(status) }))
          if (!options.some((option) => option.value === row.status)) {
            // A status no one sets here (Pending): shown, so the select isn't blank.
            options.unshift({ value: row.status as SettableProcedureStatus, label: procedureStatusLabel(row.status) })
          }
          return (
            <li key={procedure.id} className="progress-form__item">
              <div className="progress-form__head">
                <span className="progress-form__name">
                  {procedure.name}
                  {procedure.conditional ? <span className="procedure-list__conditional"> {dt('overview.procedures.conditional')}</span> : null}
                </span>
                <StatusBadge
                  label={et('progress.current', { status: procedureStatusLabel(original[procedure.id].status) })}
                  tone={procedureStatusTone(original[procedure.id].status)}
                />
              </div>
              <div className="progress-form__fields">
                <SelectField
                  label={et('progress.status', { name: procedure.name })}
                  name={`status-${procedure.id}`}
                  options={options}
                  value={row.status}
                  onChange={(value) => changeStatus(procedure, value as ProcedureStatus)}
                  error={fieldErrors[`${procedure.id}.status`]}
                  disabled={busy}
                />
                {row.status === 'Completed' ? (
                  <TextField
                    type="datetime-local"
                    label={et('progress.completedAtLabel', { name: procedure.name })}
                    name={`completedAt-${procedure.id}`}
                    value={row.completedAt}
                    onChange={(value) => update(procedure.id, { completedAt: value })}
                    min={earliest}
                    max={nowInZone(zone)}
                    required
                    requiredText={st('required')}
                    hint={et('timeHint', { zone })}
                    error={fieldErrors[`${procedure.id}.completedAt`]}
                    disabled={busy}
                  />
                ) : null}
                {row.status === 'Waived' ? (
                  <SelectField
                    label={et('progress.reasonLabel', { name: procedure.name })}
                    name={`reasonCode-${procedure.id}`}
                    options={reasonOptions}
                    placeholder={reasons.kind === 'loading' ? et('progress.reasonsLoading') : et('progress.reasonPlaceholder')}
                    value={row.reasonCode}
                    onChange={(value) => update(procedure.id, { reasonCode: value })}
                    required
                    requiredText={st('required')}
                    error={
                      fieldErrors[`${procedure.id}.reasonCode`] ??
                      (reasons.kind === 'error' ? et('progress.reasonsFailed', { message: reasons.message }) : undefined)
                    }
                    disabled={busy || reasons.kind !== 'loaded'}
                  />
                ) : null}
                {row.status === 'Waived' && reasons.kind === 'error' ? (
                  <button type="button" className="button button--small" onClick={() => setAttempt((n) => n + 1)}>
                    {et('progress.retry')}
                  </button>
                ) : null}
              </div>
            </li>
          )
        })}
      </ul>
      {evaluations.map((procedure) => (
        <p key={procedure.id} className="request-overview__empty">
          {et('progress.evaluation', { name: procedure.name })}
        </p>
      ))}
    </FormDialog>
  )
}
