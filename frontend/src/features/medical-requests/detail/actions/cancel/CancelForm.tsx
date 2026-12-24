import { CircleAlert, FileX2, ListChecks } from 'lucide-react'
import { Panel } from '../../../../../components/Panel.tsx'
import { DataTable, type DataColumn } from '../../../../../components/data/DataTable.tsx'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { SelectField } from '../../../../../components/form/SelectField.tsx'
import { TextField } from '../../../../../components/form/TextField.tsx'
import { TextareaWithCounter } from '../../../../../components/form/TextareaWithCounter.tsx'
import { KeyValueList } from '../../../../../components/layout/KeyValueCard.tsx'
import { st } from '../../scheduleDialogShared.ts'
import { DraftCallout } from '../DraftCallout.tsx'
import { ImpactChecklist } from '../ImpactChecklist.tsx'
import { at } from '../actionText.ts'
import type { CancellationStep } from '../types.ts'
import { JUSTIFICATION_MAX, cancellationImpact, needsJustification } from './cancellationForm.ts'
import type { CancelState } from './useCancelRequest.ts'

const STEP_COLUMNS: DataColumn<CancellationStep>[] = [
  { id: 'level', header: at('approval.columns.level'), cell: (step) => step.level },
  {
    id: 'approver',
    header: at('approval.columns.approver'),
    primary: true,
    cell: (step) => (
      <span className="approval-progress__approver">
        <strong>{step.approverLabel}</strong>
        {step.kind === 'Acknowledge' ? <span className="approval-progress__detail">{at('approval.acknowledges')}</span> : null}
        {step.hasApprover ? null : <span className="cancel-form__nobody">{at('cancel.workflow.nobody')}</span>}
      </span>
    ),
  },
  { id: 'due', header: at('cancel.workflow.due'), cell: (step) => at('cancel.workflow.dueValue', { count: step.dueWorkingHours }) },
]

/** Reason, effective date and justification, with what cancelling affects and who has to approve it. */
export function CancelForm({ cancel }: { cancel: CancelState }) {
  const { source, form, errors } = cancel
  if (!source || !form) {
    return null
  }
  const { preview, reasons } = source
  const busy = cancel.busy !== null
  return (
    <>
      {source.draft ? <DraftCallout createdAt={source.draft.createdAt} busy={busy} onDiscard={cancel.discardDraft} /> : null}

      <Panel title={at('cancel.details.title')} icon={<FileX2 size={18} aria-hidden="true" />}>
        <div className="edit-form">
          <KeyValueList rows={[{ id: 'type', label: at('cancel.details.type'), value: at('cancel.details.entire') }]} />
          <div className="edit-form__pair">
            <SelectField
              id="cancel-reasonCode"
              label={at('cancel.details.reason')}
              placeholder={at('reschedule.details.reasonPlaceholder')}
              options={reasons.map((reason) => ({ value: reason.code, label: reason.name }))}
              value={form.reasonCode}
              onChange={(reasonCode) => cancel.change({ reasonCode })}
              required
              requiredText={st('required')}
              error={errors.reasonCode}
              disabled={busy}
            />
            <TextField
              id="cancel-effectiveDate"
              type="date"
              label={at('cancel.details.date')}
              value={form.effectiveDate}
              min={preview.earliestEffectiveDate}
              max={preview.latestEffectiveDate ?? undefined}
              onChange={(effectiveDate) => cancel.change({ effectiveDate })}
              required
              requiredText={st('required')}
              hint={at('cancel.details.dateHint')}
              error={errors.effectiveDate}
              disabled={busy}
            />
          </div>
          <TextareaWithCounter
            id="cancel-reasonText"
            label={at('cancel.details.justification')}
            value={form.reasonText}
            onChange={(reasonText) => cancel.change({ reasonText })}
            maxLength={JUSTIFICATION_MAX}
            required={needsJustification(form, preview, reasons)}
            requiredText={st('required')}
            hint={at('cancel.details.justificationHint')}
            error={errors.reasonText}
            disabled={busy}
            formatCount={(used, max) => st('count', { used, max })}
            formatRemaining={(count) => st('remaining', { count })}
          />
          {preview.chargesMayApply ? (
            <InfoCallout tone="warning" title={at('cancel.charges.title')}>
              <p>{at('cancel.charges.text')}</p>
              <label className="cancel-form__charges">
                <input
                  id="cancel-chargesAcknowledged"
                  type="checkbox"
                  checked={form.chargesAcknowledged}
                  onChange={(event) => cancel.change({ chargesAcknowledged: event.target.checked })}
                  aria-required
                  aria-invalid={errors.chargesAcknowledged ? true : undefined}
                  aria-describedby={errors.chargesAcknowledged ? 'cancel-chargesAcknowledged-error' : undefined}
                  disabled={busy}
                />
                <span>{at('cancel.charges.acknowledge')}</span>
              </label>
              {errors.chargesAcknowledged ? (
                <p id="cancel-chargesAcknowledged-error" className="field__error">
                  <CircleAlert size={14} aria-hidden="true" />
                  {errors.chargesAcknowledged}
                </p>
              ) : null}
            </InfoCallout>
          ) : null}
        </div>
      </Panel>

      <ImpactChecklist title={at('cancel.impactTitle')} checks={cancellationImpact(preview.checks)} />

      <Panel title={at('cancel.workflow.title')} icon={<ListChecks size={18} aria-hidden="true" />}>
        {preview.steps.length === 0 ? (
          <InfoCallout tone="warning">
            <p>{at('cancel.workflow.none')}</p>
          </InfoCallout>
        ) : (
          <DataTable rows={preview.steps} columns={STEP_COLUMNS} rowKey={(step) => step.level} caption={at('cancel.workflow.caption')} />
        )}
      </Panel>
    </>
  )
}
