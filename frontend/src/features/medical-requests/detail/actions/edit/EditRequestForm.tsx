import { useState } from 'react'
import { CalendarClock, CircleAlert, Lock, Pencil, Scale, Trash2 } from 'lucide-react'
import { FormDialog } from '../../../../../components/FormDialog.tsx'
import { Panel } from '../../../../../components/Panel.tsx'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../../components/feedback/StatusBadge.tsx'
import { MoneyText } from '../../../../../components/data/MoneyText.tsx'
import { PillRadioGroup } from '../../../../../components/form/PillRadioGroup.tsx'
import { SelectableCardGroup } from '../../../../../components/form/SelectableCardGroup.tsx'
import { SelectField, type SelectOption } from '../../../../../components/form/SelectField.tsx'
import { TextField } from '../../../../../components/form/TextField.tsx'
import { TextareaWithCounter } from '../../../../../components/form/TextareaWithCounter.tsx'
import { KeyValueList } from '../../../../../components/layout/KeyValueCard.tsx'
import { t } from '../../../../../i18n/i18n.ts'
import { formatDate, formatDeployment, formatMoment } from '../../../create/format.ts'
import { parseShare } from '../../../create/wizard/formModel.ts'
import { COVERAGE_TYPES, Limits, MEDICAL_REQUEST_PRIORITIES, type CoverageType, type MedicalRequestKind, type MedicalRequestPriority } from '../../../types/medicalRequest.ts'
import type { RequestDetail } from '../../../types/requestDetail.ts'
import { requestKindLabel } from '../../detailText.ts'
import { at } from '../actionText.ts'
import type { EditCoverageSide, EditPreview, EditSplit } from '../types.ts'
import { fieldText, needsReasonText, REASON_TEXT_MAX, type EditableField } from './editForm.ts'
import type { EditRequestState } from './useEditRequest.ts'

const create = (key: string, options?: Record<string, unknown>) => t(`medicalRequests.create.${key}`, options)

type EditRequestFormProps = {
  detail: RequestDetail
  edit: EditRequestState
  /** Opens Reschedule, when the viewer may; without it the link isn't offered. */
  onReschedule?: () => void
}

/** Edit Request Information, what can't be edited and why, the change's effect, and the justification. */
export function EditRequestForm({ detail, edit, onReschedule }: EditRequestFormProps) {
  const [discarding, setDiscarding] = useState(false)
  const { source, form } = edit
  if (!source || !form) {
    return null
  }
  const { preview, options, reasons, draft } = source
  const { values } = form
  const busy = edit.busy !== null
  const field = (name: string) => preview.fields.find((candidate) => candidate.field === name)
  const material = preview.fields.some((candidate) => candidate.rule === 'Material')
  /** The field's name, marked when changing it needs approval. */
  const label = (name: EditableField) => (field(name)?.rule === 'Material' ? at('edit.materialLabel', { field: at(`edit.fields.${name}`) }) : at(`edit.fields.${name}`))
  // A unit or vessel no longer offered stays as it is until another one is chosen.
  const withPresent = (name: 'requestingUnitId' | 'deploymentId', offered: SelectOption[]) => {
    const present = field(name)?.before
    return present?.value && !offered.some((option) => option.value === present.value)
      ? { gone: true, options: [{ value: present.value, label: at('edit.noLongerOffered', { name: present.label ?? present.value }) }, ...offered] }
      : { gone: false, options: offered }
  }
  const units = withPresent('requestingUnitId', options.requestingUnits.map((unit) => ({ value: String(unit.id), label: unit.name })))
  const vessels = withPresent('deploymentId', options.deployments.map((deployment) => ({ value: String(deployment.id), label: formatDeployment(deployment) })))
  const share = parseShare(values.companySharePercent)
  const validShare = share !== null && share >= Limits.MinCompanySharePercent && share <= Limits.MaxCompanySharePercent
  const reasonRequired = needsReasonText(form, preview.fields)

  return (
    <>
      {draft ? (
        <InfoCallout title={at('edit.draft.title')}>
          <p>{at('edit.draft.text', { time: formatMoment(draft.createdAt) })}</p>
          <button type="button" className="button button--small" onClick={() => setDiscarding(true)} disabled={busy}>
            <Trash2 size={14} aria-hidden="true" />
            {at('edit.draft.discard')}
          </button>
          {discarding ? (
            <FormDialog
              title={at('edit.draft.discardTitle')}
              onSubmit={() => void edit.discardDraft().then(() => setDiscarding(false))}
              onClose={() => setDiscarding(false)}
              submitLabel={at('edit.draft.discard')}
              busyLabel={at('edit.draft.busy')}
              cancelLabel={at('edit.draft.keep')}
              busy={busy}
              tone="danger"
            >
              <p>{at('edit.draft.discardText')}</p>
            </FormDialog>
          ) : null}
        </InfoCallout>
      ) : null}

      <Panel title={at('edit.title')} icon={<Pencil size={18} aria-hidden="true" />}>
        <div className="edit-form">
          <p className="action-page__muted">{at(material ? 'edit.introMaterial' : 'edit.intro')}</p>
          <PillRadioGroup<MedicalRequestPriority>
            name="edit-priority"
            label={label('priority')}
            options={MEDICAL_REQUEST_PRIORITIES.map((priority) => ({ value: priority, label: create(`details.priority.${priority}`) }))}
            value={values.priority as MedicalRequestPriority}
            onChange={(priority) => edit.setValue('priority', priority)}
            required
            requiredText={create('details.requiredText')}
            error={edit.errors.priority}
            disabled={busy}
          />
          <div className="edit-form__pair">
            <SelectField
              id="edit-requestingUnitId"
              label={label('requestingUnitId')}
              placeholder={create('details.requestingUnit.placeholder')}
              options={units.options}
              value={values.requestingUnitId}
              onChange={(value) => edit.setValue('requestingUnitId', value)}
              required
              requiredText={create('details.requiredText')}
              error={edit.errors.requestingUnitId}
              disabled={busy}
            />
            <SelectField
              id="edit-deploymentId"
              label={label('deploymentId')}
              placeholder={at('edit.noVessel')}
              options={vessels.options}
              value={values.deploymentId}
              onChange={(value) => edit.setValue('deploymentId', value)}
              hint={vessels.options.length === 0 ? at('edit.noVessels') : undefined}
              error={edit.errors.deploymentId}
              disabled={busy}
            />
          </div>
          <SelectableCardGroup<CoverageType>
            name="edit-coverageType"
            label={label('coverageType')}
            options={COVERAGE_TYPES.map((type) => ({
              value: type,
              label: create(`serviceCoverage.coverage.${type}.label`),
              description: create(`serviceCoverage.coverage.${type}.description`),
            }))}
            value={values.coverageType === '' ? null : (values.coverageType as CoverageType)}
            onChange={(type) => edit.setValue('coverageType', type)}
            columns={3}
            required
            requiredText={create('details.requiredText')}
            error={edit.errors.coverageType}
            disabled={busy}
          />
          {values.coverageType === 'PartiallyCovered' ? (
            <div className="edit-form__share">
              <TextField
                id="edit-companySharePercent"
                label={label('companySharePercent')}
                value={values.companySharePercent}
                onChange={(value) => edit.setValue('companySharePercent', value)}
                maxLength={2}
                required
                requiredText={create('details.requiredText')}
                hint={
                  validShare
                    ? create('serviceCoverage.coverage.share.split', { company: share, crew: 100 - share })
                    : create('serviceCoverage.coverage.share.hint')
                }
                error={edit.errors.companySharePercent}
                disabled={busy}
              />
            </div>
          ) : null}
          <TextareaWithCounter
            id="edit-remarks"
            label={label('remarks')}
            value={values.remarks}
            onChange={(remarks) => edit.setValue('remarks', remarks)}
            maxLength={Limits.Remarks}
            hint={at('edit.remarksHint')}
            error={edit.errors.remarks}
            disabled={busy}
            formatCount={(used, max) => create('details.remarks.count', { used, max })}
            formatRemaining={(left) => create('details.remarks.remaining', { count: left })}
          />
        </div>
      </Panel>

      <LockedFields detail={detail} preview={preview} onReschedule={onReschedule} />
      <EffectPanel edit={edit} />

      <Panel title={at('edit.reason.title')} icon={<Scale size={18} aria-hidden="true" />}>
        <div className="edit-form">
          <SelectField
            id="edit-reasonCode"
            label={at('edit.reason.code')}
            placeholder={at('edit.reason.placeholder')}
            options={reasons.map((reason) => ({ value: reason.code, label: reason.name }))}
            value={form.reasonCode}
            onChange={(code) => edit.setReason('reasonCode', code)}
            error={edit.errors.reasonCode}
            disabled={busy}
          />
          <TextareaWithCounter
            id="edit-reasonText"
            label={at('edit.reason.text')}
            value={form.reasonText}
            onChange={(text) => edit.setReason('reasonText', text)}
            maxLength={REASON_TEXT_MAX}
            required={reasonRequired}
            requiredText={create('details.requiredText')}
            hint={at(edit.material ? 'edit.reason.hintMaterial' : 'edit.reason.hint')}
            error={edit.errors.reasonText}
            disabled={busy}
            formatCount={(used, max) => create('details.remarks.count', { used, max })}
            formatRemaining={(left) => create('details.remarks.remaining', { count: left })}
          />
        </div>
      </Panel>
    </>
  )
}

/** The read-only fields, grouped by why they can't be edited here. */
function LockedFields({ detail, preview, onReschedule }: { detail: RequestDetail; preview: EditPreview; onReschedule?: () => void }) {
  const row = (name: string) => {
    const before = preview.fields.find((field) => field.field === name)?.before ?? null
    const value =
      name === 'serviceTypeIds'
        ? detail.servicePurpose.services.join(', ')
        : name === 'requestType' && before?.value
          ? requestKindLabel(before.value as MedicalRequestKind, null)
          : fieldText(name, before)
    return { id: name, label: at(`edit.fields.${name}`), value }
  }
  // Once approved, the service target has its own due date, beside the date agreed at submission.
  const slaDue = preview.targetCompletion.basis === 'sla'
  return (
    <Panel title={at('edit.locked.title')} icon={<Lock size={18} aria-hidden="true" />}>
      <div className="edit-form__locked">
        <section aria-labelledby="edit-locked-schedule">
          <h3 id="edit-locked-schedule">{at('edit.locked.schedule.title')}</h3>
          <p className="action-page__muted">{at('edit.locked.schedule.reason')}</p>
          <KeyValueList rows={['clinicId', 'appointmentDate', 'appointmentStartTime'].map(row)} />
          {onReschedule ? (
            <button type="button" className="button button--small" onClick={onReschedule}>
              <CalendarClock size={14} aria-hidden="true" />
              {at('edit.locked.schedule.link')}
            </button>
          ) : null}
        </section>
        <section aria-labelledby="edit-locked-target">
          <h3 id="edit-locked-target">{at('edit.locked.target.title')}</h3>
          <p className="action-page__muted">{at(`edit.locked.target.${slaDue ? 'sla' : 'requested'}`)}</p>
          <KeyValueList
            rows={[
              row('targetCompletionDate'),
              ...(slaDue ? [{ id: 'sla-due', label: at('edit.locked.target.due'), value: formatDate(preview.targetCompletion.date) }] : []),
            ]}
          />
        </section>
        <section aria-labelledby="edit-locked-request">
          <h3 id="edit-locked-request">{at('edit.locked.request.title')}</h3>
          <p className="action-page__muted">{at('edit.locked.request.reason')}</p>
          <KeyValueList rows={['crewMemberId', 'requestType', 'purposeId', 'serviceTypeIds', 'packageId'].map(row)} />
        </section>
      </div>
    </Panel>
  )
}

function coverageText(side: EditCoverageSide): string {
  if (!side.coverageType) {
    return at('edit.empty')
  }
  const name = create(`serviceCoverage.coverage.${side.coverageType}.label`)
  return side.coverageType === 'PartiallyCovered' && side.companySharePercent !== null
    ? `${name} (${create('serviceCoverage.coverage.share.split', { company: side.companySharePercent, crew: 100 - side.companySharePercent })})`
    : name
}

/** What the server says the change would do: when it applies, the coverage, and the estimate for whoever may see costs. */
function EffectPanel({ edit }: { edit: EditRequestState }) {
  const { effect, changed, material } = edit
  if (!effect) {
    return null
  }
  const { coverage } = effect.preview
  // Partially Covered without a share yet has no split to show.
  const estimate = coverage.after.coverageType === 'PartiallyCovered' && coverage.after.companySharePercent === null ? null : effect.preview.estimate
  const coverageChanges = changed.includes('coverageType') || changed.includes('companySharePercent')
  const split = (side: EditSplit) => (
    <>
      {at('edit.effect.company')} <MoneyText money={side.company} /> · {at('edit.effect.crew')} <MoneyText money={side.crew} />
    </>
  )
  return (
    <Panel
      title={at('edit.effect.title')}
      icon={<CircleAlert size={18} aria-hidden="true" />}
      action={
        changed.length > 0 ? (
          <StatusBadge label={at(material ? 'edit.effect.approval' : 'edit.effect.now')} tone={material ? 'warning' : 'success'} />
        ) : undefined
      }
    >
      <p role="status" className="action-page__muted">
        {effect.checking ? at('impact.checking') : changed.length === 0 ? at('edit.effect.none') : at(material ? 'edit.effect.approvalText' : 'edit.effect.nowText')}
      </p>
      {effect.error ? <p role="alert">{at('loadFailed', { message: effect.error })}</p> : null}
      {coverageChanges ? (
        <KeyValueList
          rows={[
            { id: 'coverage-before', label: at('edit.effect.coverageBefore'), value: coverageText(coverage.before) },
            { id: 'coverage-after', label: at('edit.effect.coverageAfter'), value: coverageText(coverage.after) },
            ...(coverage.after.differsFromPolicy ? [{ id: 'policy', label: at('edit.effect.policy'), value: at('edit.effect.differs') }] : []),
            ...(estimate
              ? [
                  { id: 'total', label: at('edit.effect.total'), value: <MoneyText money={estimate.total} /> },
                  { id: 'split-before', label: at('edit.effect.splitBefore'), value: split(estimate.before) },
                  { id: 'split-after', label: at('edit.effect.splitAfter'), value: split(estimate.after) },
                ]
              : []),
          ]}
        />
      ) : null}
      {coverageChanges && estimate?.incomplete ? <p className="action-page__muted">{at('edit.effect.incomplete')}</p> : null}
    </Panel>
  )
}
