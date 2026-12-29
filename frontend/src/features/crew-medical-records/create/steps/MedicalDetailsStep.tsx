import { useState } from 'react'
import { AsyncSearchSelect } from '../../../../components/form/AsyncSearchSelect.tsx'
import { SelectField } from '../../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../../components/form/TextareaWithCounter.tsx'
import { TextField } from '../../../../components/form/TextField.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { KeyValueList } from '../../../../components/layout/KeyValueCard.tsx'
import { appPaths } from '../../../../routes/appRoute.ts'
import { formatDate } from '../../../../utils/format.ts'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import { followLink } from '../../../medical-requests/list/followLink.ts'
import { codeText } from '../../hub/recordsText.ts'
import { EXTERNAL } from '../recordForm.ts'
import type { StepProps } from '../StepProps.ts'
import { RecordLimits, type LinkableRequest } from '../types.ts'
import { ct } from '../wizardText.ts'

export function MedicalDetailsStep({ wizard, draft, values, options, services, today }: StepProps) {
  const { errors, setValue } = wizard
  // A request whose record exists already can't have a second one.
  const [recorded, setRecorded] = useState<LinkableRequest | null>(null)
  const request = values.request
  // One that isn't offered any more stays on a record that has it.
  const clinics = options.clinics.some((clinic) => clinic.id === draft.clinicId) || draft.clinicId === null
    ? options.clinics
    : [...options.clinics, { id: draft.clinicId, name: draft.clinicName ?? '' }]

  const link = (chosen: LinkableRequest | null) => {
    setRecorded(chosen?.recordNumber ? chosen : null)
    if (chosen && !chosen.recordNumber) {
      setValue('request', { id: chosen.id, number: chosen.number, fixed: false, examDate: chosen.examDate, clinic: chosen.clinic, outcome: chosen.outcome })
    }
  }

  return (
    <StepSection title={ct('steps.details')} description={ct('details.description')}>
      {request ? (
        <section className="record-wizard__linked" aria-label={ct('details.linked')}>
          <KeyValueList
            rows={[
              { id: 'request', label: ct('details.request'), value: request.number },
              { id: 'examDate', label: ct('details.examDate'), value: request.examDate ? formatDate(request.examDate) : null },
              { id: 'clinic', label: ct('details.clinic'), value: request.clinic },
              { id: 'outcome', label: ct('details.outcome'), value: request.outcome ? codeText('outcome', request.outcome) : null },
              ...(values.restrictionSummary && request.outcome === 'FitWithRestrictions'
                ? [{ id: 'restrictions', label: ct('details.restrictions'), value: values.restrictionSummary }]
                : []),
            ]}
          />
          <p className="field__hint">{ct(request.fixed ? 'details.linkedFixed' : 'details.linkedNote')}</p>
          {request.fixed ? null : (
            <button type="button" className="button button--small" onClick={() => setValue('request', null)}>
              {ct('details.unlink')}
            </button>
          )}
        </section>
      ) : (
        <AsyncSearchSelect<LinkableRequest>
          id="medicalRequestId"
          label={ct('details.link')}
          placeholder={ct('details.linkPlaceholder')}
          hint={ct('details.linkHint')}
          error={errors.medicalRequestId?.[0]}
          value={null}
          onChange={link}
          search={async (typed, _page, signal) => ({ items: await services.drafts.linkableRequests(draft.crew.crewId, typed, signal), hasMore: false })}
          getKey={(item) => item.id}
          getLabel={(item) => ct('details.linkOption', { number: item.number, purpose: item.purpose, date: formatDate(item.examDate) })}
          texts={{ noResults: ct('details.noRequests') }}
        />
      )}
      {recorded ? (
        <InfoCallout tone="warning">
          <p>{ct('details.recorded', { request: recorded.number, record: recorded.recordNumber })}</p>
          <a
            className="button button--small"
            href={appPaths.crewRecordNew({ mode: 'update', crewId: draft.crew.crewId, entryId: recorded.recordEntryId })}
            onClick={(event) => followLink(event, appPaths.crewRecordNew({ mode: 'update', crewId: draft.crew.crewId, entryId: recorded.recordEntryId }))}
          >
            {ct('details.updateInstead')}
          </a>
        </InfoCallout>
      ) : null}
      {request ? null : (
        <div className="record-wizard__fields">
          <TextField
            id="examDate"
            type="date"
            label={ct('details.examDate')}
            required
            requiredText={ct('required')}
            max={today}
            value={values.examDate}
            onChange={(date) => setValue('examDate', date)}
            error={errors.examDate?.[0]}
          />
          <SelectField
            id="clinicId"
            label={ct('details.clinic')}
            placeholder={ct('details.chooseClinic')}
            required
            requiredText={ct('required')}
            options={[...clinics.map((clinic) => ({ value: String(clinic.id), label: clinic.name })), { value: EXTERNAL, label: ct('details.external') }]}
            value={values.clinic}
            onChange={(clinic) => setValue('clinic', clinic)}
            error={errors.clinicId?.[0]}
          />
          {values.clinic === EXTERNAL ? (
            <TextField
              id="externalProvider"
              label={ct('details.provider')}
              required
              requiredText={ct('required')}
              maxLength={RecordLimits.Provider}
              value={values.externalProvider}
              onChange={(typed) => setValue('externalProvider', typed)}
              error={errors.externalProvider?.[0]}
            />
          ) : null}
          <SelectField
            id="outcome"
            label={ct('details.outcome')}
            placeholder={ct('details.chooseOutcome')}
            required
            requiredText={ct('required')}
            options={options.outcomes.map((code) => ({ value: code, label: codeText('outcome', code) }))}
            value={values.outcome}
            onChange={(outcome) => setValue('outcome', outcome)}
            error={errors.outcome?.[0]}
          />
        </div>
      )}
      {!request && values.outcome === 'FitWithRestrictions' ? (
        <TextareaWithCounter
          id="restrictionSummary"
          label={ct('details.restrictions')}
          required
          requiredText={ct('required')}
          rows={3}
          maxLength={RecordLimits.Restrictions}
          value={values.restrictionSummary}
          onChange={(typed) => setValue('restrictionSummary', typed)}
          error={errors.restrictionSummary?.[0]}
        />
      ) : null}
      <div className="record-wizard__fields">
        <TextField
          id="physicianName"
          label={ct('details.physician')}
          maxLength={RecordLimits.Physician}
          value={values.physicianName}
          onChange={(typed) => setValue('physicianName', typed)}
          error={errors.physicianName?.[0]}
        />
        <TextField
          id="physicianLicense"
          label={ct('details.license')}
          maxLength={RecordLimits.License}
          value={values.physicianLicense}
          onChange={(typed) => setValue('physicianLicense', typed)}
          error={errors.physicianLicense?.[0]}
        />
      </div>
      <TextareaWithCounter
        id="notes"
        label={ct('details.notes')}
        hint={ct('details.notesHint')}
        maxLength={RecordLimits.Notes}
        value={values.notes}
        onChange={(typed) => setValue('notes', typed)}
        error={errors.notes?.[0]}
      />
    </StepSection>
  )
}
