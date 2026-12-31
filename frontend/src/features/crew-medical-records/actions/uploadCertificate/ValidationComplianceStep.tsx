import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { PillRadioGroup } from '../../../../components/form/PillRadioGroup.tsx'
import { KeyValueCard } from '../../../../components/layout/KeyValueCard.tsx'
import { formatDate } from '../../../../utils/format.ts'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import { ImpactChecklist } from '../../../medical-requests/detail/actions/ImpactChecklist.tsx'
import type { ReviewValues } from '../../create/reviewForm.ts'
import type { KeptValidation } from '../../create/StepProps.ts'
import type { RecordDraft, WizardOptions } from '../../create/types.ts'
import { ct, LEVEL_TONES, READINESS_TONES } from '../../create/wizardText.ts'
import { codeText, COMPLIANCE_TONES, rt } from '../../hub/recordsText.ts'
import type { ComplianceResult } from '../../types.ts'
import { uploadChecks, uploadCheckText, ut } from './uploadForm.ts'

type ValidationComplianceStepProps = {
  draft: RecordDraft
  options: WizardOptions
  validation: KeptValidation
  review: ReviewValues
  /** Whether the user may close the crew member's open update request with this upload. */
  asksUpdate: boolean
  onReview: (review: ReviewValues) => void
}

/** The server's checks. They compare the entries with ImmunoCare's own data; they can't tell whether a paper is genuine. */
export function ValidationComplianceStep({ draft, options, validation, review, asksUpdate, onReview }: ValidationComplianceStepProps) {
  const { value, busy, error, retry } = validation
  const update = draft.updateRequest
  return (
    <StepSection title={ut('steps.validation')} description={ut('checksHint')}>
      <div className="upload-certificate__columns">
        <div>
          <ImpactChecklist
            title={ut('checks')}
            checks={value ? uploadChecks(value) : null}
            checking={busy}
            error={error}
            describe={(check) => uploadCheckText(check, draft, options.certificateTypes)}
            empty=""
          />
          {error ? (
            <button type="button" className="button button--small" onClick={retry}>
              {rt('retry')}
            </button>
          ) : null}
        </div>
        <KeyValueCard
          title={ut('result')}
          emptyValue={ct(busy ? 'review.checking' : 'review.unknown')}
          rows={[
            { id: 'result', label: ct('review.result'), value: value ? <StatusBadge label={ut(`results.${value.result}`)} tone={LEVEL_TONES[value.result] ?? 'neutral'} /> : null },
            {
              id: 'compliance',
              label: ct('review.compliance'),
              value: value?.compliance ? <StatusBadge label={codeText('compliance', value.compliance)} tone={COMPLIANCE_TONES[value.compliance as ComplianceResult] ?? 'neutral'} /> : null,
            },
            {
              id: 'readiness',
              label: ct('review.readiness'),
              value: value?.readiness ? <StatusBadge label={codeText('create.readiness', value.readiness)} tone={READINESS_TONES[value.readiness] ?? 'neutral'} /> : null,
            },
          ]}
          footer={value?.result === 'fail' ? <p>{ut('fixFirst')}</p> : undefined}
        />
      </div>
      <InfoCallout tone="info">
        <p>{ct('check.limits')}</p>
      </InfoCallout>
      {asksUpdate && update ? (
        <PillRadioGroup
          name="fulfilUpdateRequestId"
          label={ct('review.fulfils')}
          hint={update.dueDate ? ct('review.fulfilsDue', { date: formatDate(update.dueDate) }) : ct('review.fulfilsHint')}
          required
          requiredText={ct('required')}
          options={[
            { value: 'yes', label: ct('review.fulfilsYes') },
            { value: 'no', label: ct('review.fulfilsNo') },
          ]}
          value={review.fulfils}
          onChange={(fulfils) => onReview({ ...review, fulfils })}
        />
      ) : null}
      <label className="record-wizard__check">
        <input type="checkbox" required checked={review.confirmed} onChange={(event) => onReview({ ...review, confirmed: event.target.checked })} />
        <span>
          {ct('review.confirm')}
          <span className="field__required" aria-hidden="true">
            {' '}
            *
          </span>
        </span>
      </label>
    </StepSection>
  )
}
