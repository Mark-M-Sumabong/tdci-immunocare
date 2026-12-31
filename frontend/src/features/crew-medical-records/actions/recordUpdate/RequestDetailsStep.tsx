import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { SelectableCardGroup } from '../../../../components/form/SelectableCardGroup.tsx'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { TextField } from '../../../../components/form/TextField.tsx'
import { InitialsAvatar } from '../../../../components/layout/EntitySummaryStrip.tsx'
import { KeyValueList } from '../../../../components/layout/KeyValueCard.tsx'
import { appPaths } from '../../../../routes/appRoute.ts'
import { formatDate } from '../../../../utils/format.ts'
import { formatMoment } from '../../../medical-requests/create/format.ts'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import { followLink } from '../../../medical-requests/list/followLink.ts'
import { crewInitials } from '../../../medical-requests/tracking/hub/hubQuery.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { ct } from '../../create/wizardText.ts'
import { codeText, MEDICAL_STATUS_TONES, vesselText } from '../../hub/recordsText.ts'
import type { MedicalStatus } from '../../types.ts'
import { UPDATE_TYPES, type ChangeableRecord, type RecordUpdate, type UpdateOptions } from './types.ts'
import { recordKey, recordsFor, subjectName, upt, type Choice, type RequestForm } from './updateForm.ts'

type Crew = UpdateOptions['crew']

/** Who the update is about, with the medical status as it is now; left out where that says nothing. */
export function UpdateCrewCard({ crew, status }: { crew: Crew; status?: string | null }) {
  return (
    <section className="record-wizard__crew" aria-label={ct('crew.details')}>
      <InitialsAvatar initials={crewInitials(crew.name)} size={52} />
      <KeyValueList
        rows={[
          { id: 'name', label: ct('crew.name'), value: crew.name },
          { id: 'id', label: ct('crew.id'), value: crew.employeeNumber },
          { id: 'vessel', label: ct('crew.vessel'), value: vesselText(crew.vessel) },
          { id: 'rank', label: ct('crew.rank'), value: crew.rank },
          ...(status === undefined
            ? []
            : [
                {
                  id: 'status',
                  label: upt('crew.medicalStatus'),
                  value: status ? <StatusBadge label={codeText('medicalStatus', status)} tone={MEDICAL_STATUS_TONES[status as MedicalStatus] ?? 'neutral'} /> : null,
                },
              ]),
        ]}
      />
    </section>
  )
}

function recordLabel(record: ChangeableRecord): string {
  const name =
    record.kind === 'examination'
      ? upt('request.examOption', { number: record.recordNumber, date: record.date ? formatDate(record.date) : '' })
      : upt(record.expiresOn ? 'request.certificateOption' : 'request.certificateNoExpiry', {
          name: record.name,
          number: record.number ?? upt('request.noNumber'),
          expires: record.expiresOn ? formatDate(record.expiresOn) : '',
        })
  return record.pending ? upt('request.pendingOption', { record: name }) : name
}

type RequestDetailsStepProps = {
  options: UpdateOptions
  /** Null until it is started: only then can the type and the record be chosen. */
  update: RecordUpdate | null
  medicalStatus: string | null
  choice: Choice
  form: RequestForm
  errors: FieldErrors
  today: string
  disabled: boolean
  canCreateRecord: boolean
  onChoice: (choice: Choice) => void
  onChange: (patch: Partial<RequestForm>) => void
}

export function RequestDetailsStep({ options, update, medicalStatus, choice, form, errors, today, disabled, canCreateRecord, onChoice, onChange }: RequestDetailsStepProps) {
  const records = recordsFor(choice.type, options)
  const createPath = appPaths.crewRecordNew({ crewId: options.crew.crewId })
  // One whose assignment ended meanwhile stays a choice.
  const chosen = update?.deployment
  const deployments = chosen && !options.deployments.some((item) => item.id === chosen.id) ? [...options.deployments, chosen] : options.deployments
  const open = options.openRequest
  return (
    <StepSection title={upt('steps.request')} description={upt('request.description')}>
      <UpdateCrewCard crew={options.crew} status={medicalStatus} />
      <InfoCallout tone="info">
        <p>{upt('purposeNote')}</p>
      </InfoCallout>

      <h3 className="record-wizard__heading">{upt('request.information')}</h3>
      {update ? (
        <>
          <KeyValueList
            rows={[
              { id: 'type', label: upt('request.type'), value: upt(`types.${update.type}`) },
              { id: 'record', label: upt('request.record'), value: subjectName(update) },
            ]}
          />
          <p className="field__hint">{upt('request.fixed')}</p>
        </>
      ) : (
        <>
          <SelectableCardGroup
            name="type"
            label={upt('request.type')}
            required
            requiredText={ct('required')}
            columns={2}
            disabled={disabled}
            options={UPDATE_TYPES.filter((type) => options.types.includes(type)).map((type) => ({ value: type, label: upt(`types.${type}`), description: upt(`typeHints.${type}`) }))}
            value={choice.type || null}
            onChange={(type) => {
              const kept = recordsFor(type, options).some((record) => recordKey(record.kind, record.id) === choice.record)
              onChoice({ type, record: kept ? choice.record : '' })
            }}
            error={errors.type?.[0]}
          />
          {choice.type === 'add' && canCreateRecord ? (
            <p className="field__hint">
              {upt('request.examInstead')}{' '}
              <a href={createPath} onClick={(event) => followLink(event, createPath)}>
                {upt('request.createRecord')}
              </a>
            </p>
          ) : null}
          {choice.type && choice.type !== 'add' ? (
            <SelectField
              id="record"
              label={upt('request.record')}
              placeholder={upt('request.chooseRecord')}
              required
              requiredText={ct('required')}
              disabled={disabled || records.length === 0}
              hint={records.length === 0 ? upt('request.noRecords') : undefined}
              options={records.map((record) => ({ value: recordKey(record.kind, record.id), label: recordLabel(record) }))}
              value={choice.record}
              onChange={(record) => onChoice({ ...choice, record })}
              error={errors.record?.[0]}
            />
          ) : null}
        </>
      )}
      <SelectField
        id="reasonCode"
        label={upt('request.reason')}
        placeholder={upt('request.chooseReason')}
        required
        requiredText={ct('required')}
        disabled={disabled}
        options={options.reasons.map((reason) => ({ value: reason.code, label: reason.name }))}
        value={form.reasonCode}
        onChange={(reasonCode) => onChange({ reasonCode })}
        error={errors.reasonCode?.[0]}
      />

      <h3 className="record-wizard__heading">{upt('request.details')}</h3>
      <div className="record-wizard__fields">
        <TextField
          id="neededBy"
          type="date"
          label={upt('request.neededBy')}
          hint={upt('request.neededByHint')}
          required
          requiredText={ct('required')}
          disabled={disabled}
          min={today}
          value={form.neededBy}
          onChange={(neededBy) => onChange({ neededBy })}
          error={errors.neededBy?.[0]}
        />
        <SelectField
          id="priority"
          label={upt('request.priority')}
          required
          requiredText={ct('required')}
          disabled={disabled}
          options={options.priorities.map((code) => ({ value: code, label: codeText('actions.update.priorities', code) }))}
          value={form.priority}
          onChange={(priority) => onChange({ priority })}
          error={errors.priority?.[0]}
        />
        <SelectField
          id="deploymentId"
          label={upt('request.deployment')}
          placeholder={upt('request.noDeployment')}
          disabled={disabled}
          options={deployments.map((item) => ({
            value: String(item.id),
            label: upt('request.deploymentOption', { vessel: item.vessel, assignment: codeText('assignment', item.assignment), date: formatDate(item.joiningDate) }),
          }))}
          value={form.deploymentId}
          onChange={(deploymentId) => onChange({ deploymentId })}
          error={errors.deploymentId?.[0]}
        />
      </div>
      {open ? (
        <label className="record-wizard__check">
          <input type="checkbox" checked={form.closesRequest} disabled={disabled} onChange={(event) => onChange({ closesRequest: event.target.checked })} />
          <span>{open.dueDate ? upt('request.closesRequestDue', { date: formatDate(open.dueDate) }) : upt('request.closesRequest')}</span>
        </label>
      ) : null}
      {options.recent.length > 0 ? (
        <details>
          <summary>{upt('request.recent')}</summary>
          <ul className="record-update__recent">
            {options.recent.map((item) => {
              const path = appPaths.crewRecordUpdate(item.id)
              return (
                <li key={item.id}>
                  <a href={path} onClick={(event) => followLink(event, path)}>
                    {upt('request.recentItem', {
                      number: item.number,
                      type: codeText('actions.update.types', item.type),
                      status: codeText('actions.update.statuses', item.status),
                      date: formatMoment(item.submittedAt),
                    })}
                  </a>
                </li>
              )
            })}
          </ul>
        </details>
      ) : null}
    </StepSection>
  )
}
