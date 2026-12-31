import { ClipboardList, Paperclip, Pencil, UserRound } from 'lucide-react'
import { ChangeSummaryTable } from '../../../../components/data/ChangeSummaryTable.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { KeyValueCard } from '../../../../components/layout/KeyValueCard.tsx'
import { Panel } from '../../../../components/Panel.tsx'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import type { WizardOptions } from '../../create/types.ts'
import { ct } from '../../create/wizardText.ts'
import { codeText, vesselText } from '../../hub/recordsText.ts'
import type { RecordUpdate, UpdateStep } from './types.ts'
import { UpdateChecks } from './UpdateChecks.tsx'
import { fieldText, upt } from './updateForm.ts'
import { changeTexts, requestRows } from './updateText.ts'

type ReviewSubmitStepProps = {
  update: RecordUpdate
  options: WizardOptions
  confirmed: boolean
  busy: boolean
  onConfirm: (confirmed: boolean) => void
  onStep: (step: UpdateStep) => void
}

/** Steps 1 to 3 at a glance, as saved, and what sending it will do. */
export function ReviewSubmitStep({ update, options, confirmed, busy, onConfirm, onStep }: ReviewSubmitStepProps) {
  const edit = (step: UpdateStep) => (
    <button type="button" className="button button--small" disabled={busy} onClick={() => onStep(step)}>
      <Pencil size={14} aria-hidden="true" />
      {upt('review.edit')}
      <span className="visually-hidden"> {upt(`steps.${step}`)}</span>
    </button>
  )
  const outcome = update.needsApproval === false ? 'direct' : 'needsApproval'
  return (
    <StepSection title={upt('steps.review')} description={upt('review.description')}>
      <div className="record-wizard__cards">
        <KeyValueCard
          title={upt('steps.request')}
          titleIcon={<UserRound size={18} aria-hidden="true" />}
          action={edit('request')}
          rows={[
            { id: 'crew', label: upt('review.crew'), value: `${update.crew.name} (${update.crew.employeeNumber})` },
            { id: 'vessel', label: ct('crew.vessel'), value: vesselText(update.crew.vessel) },
            ...requestRows(update),
          ]}
        />
        <Panel title={upt('review.documents')} icon={<Paperclip size={18} aria-hidden="true" />} action={edit('documents')}>
          {update.documents.length === 0 ? (
            <p>{upt('review.noDocuments')}</p>
          ) : (
            <ul className="record-update__recent">
              {update.documents.map((item) => (
                <li key={item.id}>
                  {item.ofCertificate ? upt('documents.certificateFile') : item.documentType} — {item.fileName}
                </li>
              ))}
            </ul>
          )}
        </Panel>
      </div>
      <Panel title={upt('review.changes')} icon={<ClipboardList size={18} aria-hidden="true" />} action={edit('information')}>
        <Changes update={update} options={options} />
      </Panel>
      <UpdateChecks update={update} options={options} withDocuments />
      <InfoCallout tone={outcome === 'direct' ? 'warning' : 'info'} title={upt(`review.${outcome}.title`)}>
        <p>{upt(`review.${outcome}.text`)}</p>
      </InfoCallout>
      <label className="record-wizard__check">
        <input type="checkbox" required checked={confirmed} disabled={busy} onChange={(event) => onConfirm(event.target.checked)} />
        <span>
          {upt('review.confirm')}
          <span className="field__required" aria-hidden="true">
            {' '}
            *
          </span>
        </span>
      </label>
    </StepSection>
  )
}

/** Only what changes, as the server has it. */
export function Changes({ update, options }: { update: RecordUpdate; options: WizardOptions | null }) {
  // Without the choices a certificate's type is known by the subject's name.
  const text = (field: string, value: string | null) =>
    field === 'certificateType' && value && !options ? (update.subject.name ?? value) : fieldText(field, value, options)
  return (
    <ChangeSummaryTable
      {...changeTexts()}
      caption={upt('review.changes')}
      rows={update.fields
        .filter((item) => item.changed)
        .map((item) => ({ id: item.field, label: codeText('actions.update.fields', item.field), current: text(item.field, item.current), updated: text(item.field, item.updated), changed: true }))}
      empty={<p>{upt('information.noChanges')}</p>}
    />
  )
}
