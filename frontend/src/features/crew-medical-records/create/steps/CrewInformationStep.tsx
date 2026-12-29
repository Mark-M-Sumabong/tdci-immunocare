import { UserRound } from 'lucide-react'
import { AsyncSearchSelect } from '../../../../components/form/AsyncSearchSelect.tsx'
import { SelectableCardGroup } from '../../../../components/form/SelectableCardGroup.tsx'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { TextField } from '../../../../components/form/TextField.tsx'
import { InitialsAvatar } from '../../../../components/layout/EntitySummaryStrip.tsx'
import { KeyValueList } from '../../../../components/layout/KeyValueCard.tsx'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import { crewInitials } from '../../../medical-requests/tracking/hub/hubQuery.ts'
import { codeText, vesselText } from '../../hub/recordsText.ts'
import type { RecordDraftsService } from '../../services/recordDrafts.ts'
import type { StepProps } from '../StepProps.ts'
import { RecordLimits, type RecordDraft, type WizardCrew } from '../types.ts'
import { coverageName, ct } from '../wizardText.ts'

/** Who the record is for: the first thing in every mode. */
export function CrewChoice({ drafts, disabled, onChoose }: { drafts: RecordDraftsService; disabled: boolean; onChoose: (crewId: number) => void }) {
  return (
    <AsyncSearchSelect<WizardCrew>
      label={ct('crew.search')}
      placeholder={ct('crew.searchPlaceholder')}
      hint={ct('crew.searchHint')}
      required
      requiredText={ct('required')}
      value={null}
      disabled={disabled}
      onChange={(crew) => (crew ? onChoose(crew.id) : undefined)}
      search={drafts.searchCrew}
      getKey={(crew) => crew.id}
      getLabel={(crew) => crew.displayName}
    />
  )
}

/** The crew member from the crew data: shown, never typed here. */
export function CrewDetails({ crew, record, onChange, disabled }: { crew: RecordDraft['crew']; record?: string; onChange?: () => void; disabled?: boolean }) {
  return (
    <section className="record-wizard__crew" aria-label={ct('crew.details')}>
      {/* TODO(photo): initials until the crew data has photos. */}
      <InitialsAvatar initials={crewInitials(crew.name)} size={52} />
      <KeyValueList
        rows={[
          { id: 'id', label: ct('crew.id'), value: crew.employeeNumber },
          { id: 'name', label: ct('crew.name'), value: crew.name },
          { id: 'rank', label: ct('crew.rank'), value: crew.rank },
          { id: 'vessel', label: ct('crew.vessel'), value: crew.vessel?.name },
          { id: 'assignment', label: ct('crew.assignment'), value: crew.vessel ? codeText('assignment', crew.vessel.assignment) : vesselText(null) },
          ...(record ? [{ id: 'record', label: ct('crew.updating'), value: record }] : []),
        ]}
      />
      {onChange ? (
        <button type="button" className="button button--small" disabled={disabled} onClick={onChange}>
          <UserRound size={14} aria-hidden="true" />
          {ct('crew.change')}
        </button>
      ) : null}
    </section>
  )
}

export function CrewInformationStep({ wizard, draft, values, options }: StepProps) {
  const { errors, setValue, busy } = wizard
  const all = values.coverage.length === options.coverage.length
  return (
    <StepSection title={ct('steps.crew')} description={ct('crew.description')}>
      <CrewDetails
        crew={draft.crew}
        record={draft.base?.recordNumber}
        disabled={busy !== null}
        onChange={draft.mode === 'update' ? undefined : () => void wizard.leaveDraft()}
      />
      <div className="record-wizard__fields">
        <SelectField
          id="purpose"
          label={ct('crew.purpose')}
          placeholder={ct('crew.choosePurpose')}
          required
          requiredText={ct('required')}
          options={options.purposes.map((code) => ({ value: code, label: codeText('create.purpose', code) }))}
          value={values.purpose}
          onChange={(purpose) => setValue('purpose', purpose)}
          error={errors.purpose?.[0]}
        />
        {values.purpose === 'Other' ? (
          <TextField
            id="purposeOtherText"
            label={ct('crew.specifyPurpose')}
            required
            requiredText={ct('required')}
            maxLength={RecordLimits.Other}
            value={values.purposeOtherText}
            onChange={(typed) => setValue('purposeOtherText', typed)}
            error={errors.purposeOtherText?.[0]}
          />
        ) : null}
      </div>
      <SelectableCardGroup
        multiple
        name="coverage"
        label={ct('crew.coverage')}
        hint={ct('crew.coverageHint')}
        required
        requiredText={ct('required')}
        columns={3}
        className="record-wizard__coverage"
        options={options.coverage.map((code) => ({ value: code, label: coverageName(code) }))}
        value={values.coverage}
        onChange={(coverage) => setValue('coverage', coverage)}
        error={errors.coverage?.[0]}
      />
      <button type="button" className="button button--small record-wizard__select-all" onClick={() => setValue('coverage', all ? [] : [...options.coverage])}>
        {ct(all ? 'crew.clearAll' : 'crew.selectAll')}
      </button>
      {values.coverage.includes('Other') ? (
        <TextField
          id="coverageOtherText"
          label={ct('crew.specifyCoverage')}
          required
          requiredText={ct('required')}
          maxLength={RecordLimits.Other}
          value={values.coverageOtherText}
          onChange={(typed) => setValue('coverageOtherText', typed)}
          error={errors.coverageOtherText?.[0]}
        />
      ) : null}
    </StepSection>
  )
}
