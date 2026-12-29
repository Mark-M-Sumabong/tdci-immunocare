import { useId, useRef, useState } from 'react'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { ApiProblem, describeProblem } from '../../medical-requests/services/http.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import type { RecordUpdateRequestService } from '../services/recordUpdateRequests.ts'
import type { CrewRecordRow } from '../types.ts'
import { ht } from './recordsText.ts'
import { EMPTY_UPDATE, readUpdateForm, type UpdateErrors, type UpdateForm } from './updateForm.ts'

type RequestRecordUpdateDialogProps = {
  crew: CrewRecordRow
  today: string
  service: RecordUpdateRequestService
  onClose: () => void
  onSent: () => void
}

/** Asks a colleague to update the record (decision 11). There is no free text, so no medical detail can be typed. */
export function RequestRecordUpdateDialog({ crew, today, service, onClose, onSent }: RequestRecordUpdateDialogProps) {
  const dueId = useId()
  const options = useKept('options', (signal) => service.options(signal))
  const [form, setForm] = useState<UpdateForm>(EMPTY_UPDATE)
  const [errors, setErrors] = useState<UpdateErrors>({})
  const [problem, setProblem] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  // One key per attempt: sending the same answers again after no reply never asks twice.
  const key = useRef<string | null>(null)

  const change = (patch: Partial<UpdateForm>) => {
    key.current = null
    setForm({ ...form, ...patch })
    setErrors({})
  }

  const submit = async () => {
    const read = readUpdateForm(form, today)
    if ('errors' in read) {
      setErrors(read.errors)
      return
    }
    setBusy(true)
    setProblem(null)
    key.current ??= crypto.randomUUID()
    try {
      await service.create(crew.crewId, read.input, key.current)
      onSent()
    } catch (error) {
      setBusy(false)
      const fields = error instanceof ApiProblem ? error.fieldErrors : {}
      const named = { reasonCode: fields.reasonCode?.[0], dueDate: fields.dueDate?.[0], assigneeUserId: fields.assigneeUserId?.[0] }
      setErrors(named)
      setProblem(Object.values(named).some(Boolean) ? null : describeProblem(error))
    }
  }

  const { value } = options
  return (
    <FormDialog
      title={ht('update.title')}
      description={ht('update.intro', { name: crew.name })}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={ht('update.submit')}
      cancelLabel={ht('update.cancel')}
      busyLabel={ht('update.busy')}
      busy={busy}
      error={problem ?? options.error}
      submitDisabled={!value || value.assignees.length === 0}
    >
      {value ? (
        <>
          <SelectField
            label={ht('update.reason')}
            placeholder={ht('update.chooseReason')}
            options={value.reasons.map((reason) => ({ value: reason.code, label: reason.name }))}
            value={form.reasonCode}
            onChange={(reasonCode) => change({ reasonCode })}
            required
            requiredText={ht('update.required')}
            error={errors.reasonCode}
            disabled={busy}
          />
          <SelectField
            label={ht('update.assignee')}
            placeholder={ht('update.chooseAssignee')}
            options={value.assignees.map((user) => ({ value: String(user.id), label: user.name }))}
            value={form.assigneeUserId}
            onChange={(assigneeUserId) => change({ assigneeUserId })}
            required
            requiredText={ht('update.required')}
            hint={value.assignees.length === 0 ? ht('update.noAssignees') : undefined}
            error={errors.assigneeUserId}
            disabled={busy}
          />
          <div className="field">
            <label className="field__label" htmlFor={dueId}>
              {ht('update.dueDate')}
            </label>
            <input
              id={dueId}
              type="date"
              className="field__control"
              min={today}
              value={form.dueDate}
              disabled={busy}
              aria-invalid={errors.dueDate ? true : undefined}
              aria-describedby={errors.dueDate ? `${dueId}-error` : undefined}
              onChange={(event) => change({ dueDate: event.target.value })}
            />
            {errors.dueDate ? (
              <p id={`${dueId}-error`} className="field__error">
                {errors.dueDate}
              </p>
            ) : null}
          </div>
        </>
      ) : options.error ? null : (
        <p role="status">{ht('update.loading')}</p>
      )}
    </FormDialog>
  )
}
