import { useState } from 'react'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { TextField } from '../../../../components/form/TextField.tsx'
import { FormDialog } from '../../../../components/FormDialog.tsx'
import { ApiProblem } from '../../../medical-requests/services/http.ts'
import type { SummaryTemplatesService } from '../../services/summaryTemplates.ts'
import type { SummaryForm } from './summaryForm.ts'
import { st, summaryProblem } from './summaryText.ts'
import { MAX_TEMPLATE_NAME, type SummaryTemplate } from './types.ts'

type SaveTemplateDialogProps = {
  form: SummaryForm
  taken: number
  max: number
  service: SummaryTemplatesService
  onClose: () => void
  onSaved: (name: string) => void
}

/** Keeps the type, sections and format for next time (E8): neither the period, the notes nor the crew member. */
export function SaveTemplateDialog({ form, taken, max, service, onClose, onSaved }: SaveTemplateDialogProps) {
  const [name, setName] = useState('')
  const [busy, setBusy] = useState(false)
  const [wrong, setWrong] = useState<string | undefined>()
  const [problem, setProblem] = useState<string | null>(null)
  const full = taken >= max

  const save = async () => {
    const typed = name.trim()
    if (!typed) {
      setWrong(st('templates.nameMissing'))
      return
    }
    setBusy(true)
    setWrong(undefined)
    setProblem(null)
    try {
      await service.save({ name: typed, type: form.type, sections: form.sections, format: form.format })
      onSaved(typed)
    } catch (error) {
      setBusy(false)
      const fields = error instanceof ApiProblem && error.kind === 'validation' ? error.fieldErrors : {}
      const field = fields.name?.[0]
      setWrong(field)
      setProblem(field ? null : (Object.values(fields)[0]?.[0] ?? summaryProblem(error)))
    }
  }
  return (
    <FormDialog
      title={st('templates.save')}
      description={st('templates.text')}
      submitLabel={st('templates.saveIt')}
      cancelLabel={st('cancel')}
      busyLabel={st('saving')}
      busy={busy}
      error={problem}
      submitDisabled={full}
      submitDescribedBy={full ? 'summary-templates-full' : undefined}
      onClose={onClose}
      onSubmit={() => void save()}
    >
      {full ? (
        <InfoCallout tone="warning">
          <p id="summary-templates-full">{st('problems.template-limit')}</p>
        </InfoCallout>
      ) : null}
      <TextField id="summaryTemplateName" label={st('templates.name')} maxLength={MAX_TEMPLATE_NAME} value={name} disabled={busy || full} error={wrong} hint={st('templates.nameHint')} onChange={setName} />
    </FormDialog>
  )
}

type DeleteTemplateDialogProps = { template: SummaryTemplate; service: SummaryTemplatesService; onClose: () => void; onDeleted: () => void }

export function DeleteTemplateDialog({ template, service, onClose, onDeleted }: DeleteTemplateDialogProps) {
  const [busy, setBusy] = useState(false)
  const [problem, setProblem] = useState<string | null>(null)
  const remove = async () => {
    setBusy(true)
    setProblem(null)
    try {
      await service.remove(template.id)
      onDeleted()
    } catch (error) {
      setBusy(false)
      setProblem(summaryProblem(error))
    }
  }
  return (
    <FormDialog
      title={st('templates.delete')}
      submitLabel={st('templates.delete')}
      cancelLabel={st('cancel')}
      busyLabel={st('saving')}
      tone="danger"
      busy={busy}
      error={problem}
      onClose={onClose}
      onSubmit={() => void remove()}
    >
      <p>{st('templates.deleteText', { name: template.name })}</p>
    </FormDialog>
  )
}
