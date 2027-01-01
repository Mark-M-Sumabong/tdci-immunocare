import { useId, useState } from 'react'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { ApiProblem, describeProblem } from '../../medical-requests/services/http.ts'
import { ht } from '../hub/recordsText.ts'
import type { RecordRequestsService } from '../services/recordRequests.ts'
import { isUnchanged, readReassignForm, reassignForm } from './requestQuery.ts'
import { qt } from './requestText.ts'
import type { RecordRequestRow } from './types.ts'

type ReassignDialogProps = {
  row: RecordRequestRow
  /** Who can be asked now; null while that isn't known. */
  assignable: readonly { id: number; name: string }[] | null
  today: string
  service: RecordRequestsService
  /** `outdated`: somebody else changed the request, so the list isn't right any more. */
  onClose: (outdated: boolean) => void
  onDone: () => void
}

/** Gives an open request to someone else, or changes when it is needed (record-requests.md, D5). */
export function ReassignDialog({ row, assignable, today, service, onClose, onDone }: ReassignDialogProps) {
  const dueId = useId()
  const unchangedId = useId()
  const [form, setForm] = useState(() => reassignForm(row))
  const [errors, setErrors] = useState<{ assigneeUserId?: string; dueDate?: string }>({})
  const [problem, setProblem] = useState<string | null>(null)
  const [outdated, setOutdated] = useState(false)
  const [busy, setBusy] = useState(false)
  const unchanged = isUnchanged(form, row)

  const change = (patch: Partial<typeof form>) => {
    setForm({ ...form, ...patch })
    setErrors({})
  }

  const submit = async () => {
    const read = readReassignForm(form, row, today)
    if ('errors' in read) {
      setErrors({
        assigneeUserId: read.errors.assigneeUserId ? ht('update.assigneeMissing') : undefined,
        dueDate: read.errors.dueDate ? ht('update.dueDatePassed') : undefined,
      })
      return
    }
    setBusy(true)
    setProblem(null)
    try {
      await service.reassign(row.id, read.input)
      onDone()
    } catch (error) {
      setBusy(false)
      const fields = error instanceof ApiProblem ? error.fieldErrors : {}
      const named = { assigneeUserId: fields.assigneeUserId?.[0], dueDate: fields.dueDate?.[0] }
      setErrors(named)
      setOutdated(error instanceof ApiProblem && error.kind === 'conflict')
      setProblem(named.assigneeUserId || named.dueDate ? null : describeProblem(error))
    }
  }

  // Whoever has it now may no longer be one who can be asked, and can still keep it.
  const people = [...(assignable ?? [])]
  const { assignee } = row
  if (assignee && !people.some((person) => person.id === assignee.id)) people.unshift(assignee)
  return (
    <FormDialog
      title={qt('reassign.title')}
      description={qt('reassign.text', { name: row.crewName })}
      onSubmit={() => void submit()}
      onClose={() => onClose(outdated)}
      submitLabel={qt('reassign.submit')}
      cancelLabel={ht('update.keep')}
      busyLabel={qt('reassign.busy')}
      busy={busy}
      error={problem}
      submitDisabled={unchanged || outdated}
      submitDescribedBy={unchanged ? unchangedId : undefined}
    >
      <SelectField
        label={ht('update.assignee')}
        placeholder={ht('update.chooseAssignee')}
        options={people.map((person) => ({ value: String(person.id), label: person.name }))}
        value={form.assigneeUserId}
        onChange={(assigneeUserId) => change({ assigneeUserId })}
        required
        requiredText={ht('update.required')}
        hint={assignable ? undefined : ht('update.loading')}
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
      {unchanged ? (
        <p id={unchangedId} className="field__hint">
          {qt('reassign.unchanged')}
        </p>
      ) : null}
    </FormDialog>
  )
}
