import type { ReactNode } from 'react'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { TextField } from '../../../../components/form/TextField.tsx'
import { Panel } from '../../../../components/Panel.tsx'
import { StatusChecklist, type StatusChecklistItem } from '../../../../components/StatusChecklist.tsx'
import { appPaths } from '../../../../routes/appRoute.ts'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import { followLink } from '../../../medical-requests/list/followLink.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { codeText } from '../../hub/recordsText.ts'
import { UpdateCrewCard } from '../recordUpdate/RequestDetailsStep.tsx'
import { MAX_VESSEL, type ClearanceForm } from './clearanceForm.ts'
import { clt, dayText, statusBadge } from './clearanceText.ts'
import type { Clearance, ClearanceChecks, ClearanceReadiness } from './types.ts'

/** Every required certificate, by name and expiry only. */
function certificateItems(checks: ClearanceChecks): StatusChecklistItem[] {
  return checks.checks.map(({ typeCode, typeName, status, expiresOn, required }) => {
    const label = codeText('certificateStatus', status)
    const good = status === 'valid' || status === 'expiring'
    return {
      id: typeCode,
      label: typeName,
      status: !required ? 'warning' : good ? 'passed' : 'failed',
      detail: !required ? clt('readiness.toBeConfirmed', { status: label }) : expiresOn ? clt('readiness.line', { status: label, date: dayText(expiresOn) }) : label,
    }
  })
}

/** Whether the crew member can be cleared now, and why. `stopped`: a clearance that was on its way can't go on. */
export function ReadinessResult({ readiness, stopped = false, children }: { readiness: ClearanceChecks; stopped?: boolean; children?: ReactNode }) {
  const { ready, withRestrictions, reason } = readiness
  return (
    <>
      <InfoCallout
        tone={!ready ? 'danger' : withRestrictions ? 'warning' : 'success'}
        title={clt(!ready ? 'readiness.blocked' : withRestrictions ? 'readiness.readyRestricted' : 'readiness.ready')}
      >
        <p>{codeText('actions.clearance.readiness.reasons', reason)}</p>
        {ready ? null : <p>{clt(stopped ? 'readiness.changed' : 'readiness.fix')}</p>}
        {children}
      </InfoCallout>
      <Panel title={clt('readiness.checks')}>
        {readiness.checks.length === 0 ? (
          <p className="hub__muted">{clt('readiness.noChecks')}</p>
        ) : (
          <StatusChecklist
            label={clt('readiness.checks')}
            statusText={{ passed: clt('readiness.met'), failed: clt('readiness.notMet'), warning: clt('readiness.attention') }}
            items={certificateItems(readiness)}
          />
        )}
        {ready && readiness.certificatesValidUntil ? <p className="hub__muted">{clt('readiness.until', { date: dayText(readiness.certificatesValidUntil) })}</p> : null}
      </Panel>
    </>
  )
}

type ReviewReadinessStepProps = {
  options: ClearanceReadiness
  clearance: Clearance | null
  form: ClearanceForm
  errors: FieldErrors
  disabled: boolean
  onChange: (patch: Partial<ClearanceForm>) => void
}

/** Step 1: who, whether they can be cleared, and for which deployment. */
export function ReviewReadinessStep({ options, clearance, form, errors, disabled, onChange }: ReviewReadinessStepProps) {
  const { crew, readiness, open, recent } = options
  const recordPath = appPaths.crewRecordInList(crew.crewId, crew.employeeNumber)
  const blocked = clearance === null && open !== null
  return (
    <StepSection title={clt('steps.readiness')} description={clt('readiness.description')}>
      <UpdateCrewCard crew={crew} status={crew.medicalStatus} />
      <ReadinessResult readiness={readiness}>
        {readiness.ready ? null : (
          <a className="button button--small" href={recordPath} onClick={(event) => followLink(event, recordPath)}>
            {clt('readiness.openRecord')}
          </a>
        )}
      </ReadinessResult>
      {blocked && open ? (
        <InfoCallout tone="warning" title={clt('open.title')}>
          <p>{clt('open.text', { by: open.createdByName ?? clt('open.someone'), status: codeText('actions.clearance.statuses', open.status) })}</p>
          {/* Somebody else's draft can't be opened. */}
          {open.mine || open.status !== 'draft' ? (
            <a className="button button--small" href={appPaths.crewClearance(open.id)} onClick={(event) => followLink(event, appPaths.crewClearance(open.id))}>
              {clt('open.view')}
            </a>
          ) : null}
        </InfoCallout>
      ) : null}
      {readiness.ready && !blocked ? <DeploymentFields options={options} form={form} errors={errors} disabled={disabled} clearance={clearance} onChange={onChange} /> : null}
      {recent.length > 0 ? (
        <Panel title={clt('readiness.recent')}>
          <ul className="clearance__recent">
            {recent.map((item) => {
              const badge = statusBadge({ status: item.status, validity: item.validity })
              const path = appPaths.crewClearance(item.id)
              return (
                <li key={item.id}>
                  <a href={path} onClick={(event) => followLink(event, path)}>
                    {clt('readiness.recentLine', { number: item.number ?? '', vessel: item.vessel ?? '', date: dayText(item.validUntil) })}
                  </a>{' '}
                  <StatusBadge label={badge.label} tone={badge.tone} />
                </li>
              )
            })}
          </ul>
        </Panel>
      ) : null}
    </StepSection>
  )
}

function DeploymentFields({ options, clearance, form, errors, disabled, onChange }: ReviewReadinessStepProps) {
  // One whose assignment ended meanwhile stays a choice; the server says when it can't be used.
  const gone =
    clearance?.deploymentId && !options.deployments.some((item) => item.id === clearance.deploymentId)
      ? [{ id: clearance.deploymentId, vessel: clearance.vessel ?? '', joiningDate: clearance.joinDate ?? '' }]
      : []
  const deployments = [...options.deployments, ...gone]
  const fixed = form.deploymentId !== ''
  return (
    <>
      <h3 className="record-wizard__heading">{clt('deployment.title')}</h3>
      <div className="record-wizard__fields">
        <SelectField
          id="deploymentType"
          label={clt('deployment.type')}
          required
          requiredText={clt('required')}
          disabled={disabled}
          options={options.deploymentTypes.map((type) => ({ value: type, label: codeText('actions.clearance.types', type) }))}
          value={form.deploymentType}
          onChange={(deploymentType) => onChange({ deploymentType })}
          error={errors.deploymentType?.[0]}
        />
        {deployments.length > 0 ? (
          <SelectField
            id="deploymentId"
            label={clt('deployment.assignment')}
            placeholder={clt('deployment.otherAssignment')}
            disabled={disabled}
            options={deployments.map((item) => ({ value: String(item.id), label: clt('deployment.option', { vessel: item.vessel, date: dayText(item.joiningDate) }) }))}
            value={form.deploymentId}
            onChange={(deploymentId) => {
              const chosen = deployments.find((item) => String(item.id) === deploymentId)
              onChange({ deploymentId, ...(chosen ? { vessel: chosen.vessel, joinDate: chosen.joiningDate } : {}) })
            }}
            error={errors.deploymentId?.[0]}
          />
        ) : null}
        <TextField
          id="vessel"
          label={clt('deployment.vessel')}
          required
          requiredText={clt('required')}
          maxLength={MAX_VESSEL}
          disabled={disabled || fixed}
          hint={fixed ? clt('deployment.fromAssignment') : undefined}
          value={form.vessel}
          onChange={(vessel) => onChange({ vessel })}
          error={errors.vessel?.[0]}
        />
        <TextField
          id="joinDate"
          type="date"
          label={clt('deployment.joinDate')}
          required
          requiredText={clt('required')}
          disabled={disabled || fixed}
          hint={fixed ? clt('deployment.fromAssignment') : undefined}
          value={form.joinDate}
          onChange={(joinDate) => onChange({ joinDate })}
          error={errors.joinDate?.[0]}
        />
        <TextField
          id="endDate"
          type="date"
          label={clt('deployment.endDate')}
          min={form.joinDate || undefined}
          disabled={disabled}
          hint={clt('deployment.endHint')}
          value={form.endDate}
          onChange={(endDate) => onChange({ endDate })}
          error={errors.endDate?.[0]}
        />
      </div>
    </>
  )
}
