import { ClipboardCheck, FileCheck2, Paperclip, Pencil, ShieldCheck, Stethoscope, UserRound } from 'lucide-react'
import type { ReactNode } from 'react'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { PillRadioGroup } from '../../../../components/form/PillRadioGroup.tsx'
import { TextareaWithCounter } from '../../../../components/form/TextareaWithCounter.tsx'
import { KeyValueCard, type KeyValueRow } from '../../../../components/layout/KeyValueCard.tsx'
import { formatDate } from '../../../../utils/format.ts'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import type { ComplianceResult } from '../../types.ts'
import { codeText, COMPLIANCE_TONES, rt, vesselText } from '../../hub/recordsText.ts'
import type { KeptValidation, StepProps } from '../StepProps.ts'
import type { ReviewValues } from '../reviewForm.ts'
import { RecordLimits, type WizardStepId } from '../types.ts'
import { coverageName, ct, LEVEL_TONES, purposeName, READINESS_TONES } from '../wizardText.ts'

type ReviewCreateStepProps = StepProps & {
  validation: KeptValidation
  review: ReviewValues
  onReview: (review: ReviewValues) => void
  onStep: (step: WizardStepId) => void
}

export function ReviewCreateStep({ wizard, draft, values, validation, review, onReview, onStep }: ReviewCreateStepProps) {
  const withdrawn = Object.keys(values.withdrawals).length
  const replaced = draft.certificates.filter((certificate) => certificate.replacesCertificateId !== null).length
  const update = draft.updateRequest

  const card = (step: WizardStepId, icon: ReactNode, rows: KeyValueRow[]) => (
    <KeyValueCard
      title={ct(`steps.${step}`)}
      titleIcon={icon}
      rows={rows}
      action={
        <button type="button" className="button button--small" disabled={wizard.busy !== null} onClick={() => onStep(step)}>
          <Pencil size={14} aria-hidden="true" />
          {ct('review.edit')}
          <span className="visually-hidden"> {ct(`steps.${step}`)}</span>
        </button>
      }
    />
  )
  const crewRows: KeyValueRow[] = [
    { id: 'crew', label: ct('crew.name'), value: draft.crew.name },
    { id: 'id', label: ct('crew.id'), value: draft.crew.employeeNumber },
    { id: 'rank', label: ct('crew.rank'), value: draft.crew.rank },
    { id: 'vessel', label: ct('crew.vessel'), value: vesselText(draft.crew.vessel) },
  ]

  return (
    <StepSection title={ct('steps.review')} description={ct('review.description')}>
      <div className="record-wizard__cards">
        {draft.mode === 'certificates' ? (
          <KeyValueCard title={ct('steps.crew')} titleIcon={<UserRound size={18} aria-hidden="true" />} rows={crewRows} />
        ) : (
          <>
            {card('crew', <UserRound size={18} aria-hidden="true" />, [
              ...crewRows,
              { id: 'purpose', label: ct('crew.purpose'), value: values.purpose ? purposeName(values.purpose, values.purposeOtherText) : null },
              { id: 'coverage', label: ct('crew.coverage'), value: values.coverage.map((code) => coverageName(code, values.coverageOtherText)).join(', ') },
            ])}
            {card('details', <Stethoscope size={18} aria-hidden="true" />, [
              { id: 'examDate', label: ct('details.examDate'), value: draft.examDate ? formatDate(draft.examDate) : null },
              { id: 'provider', label: ct('details.clinic'), value: draft.clinicName ?? draft.externalProvider },
              { id: 'physician', label: ct('details.physician'), value: [draft.physicianName, draft.physicianLicense].filter(Boolean).join(' · ') },
              { id: 'outcome', label: ct('details.outcome'), value: draft.outcome ? codeText('outcome', draft.outcome) : null },
              ...(draft.restrictionSummary ? [{ id: 'restrictions', label: ct('details.restrictions'), value: draft.restrictionSummary }] : []),
              ...(draft.request ? [{ id: 'request', label: ct('details.request'), value: draft.request.number }] : []),
              { id: 'notes', label: ct('details.notes'), value: draft.notes },
            ])}
          </>
        )}
        {card('certificates', <FileCheck2 size={18} aria-hidden="true" />, [
          ...draft.certificates.map((certificate) => ({
            id: `certificate-${certificate.id}`,
            label: certificate.typeName,
            value: certificate.expiresOn ? ct('certificates.expires', { date: formatDate(certificate.expiresOn) }) : ct('certificates.noExpiry'),
          })),
          ...(draft.certificates.length === 0 ? [{ id: 'none', label: ct('review.new'), value: ct('certificates.none') }] : []),
          ...(replaced ? [{ id: 'replaced', label: ct('held.replaced'), value: String(replaced) }] : []),
          ...(withdrawn ? [{ id: 'withdrawn', label: ct('held.withdrawn'), value: String(withdrawn) }] : []),
        ])}
        {card('attachments', <Paperclip size={18} aria-hidden="true" />, [
          { id: 'files', label: ct('attachments.list'), value: String(draft.attachments.length) },
          ...(values.noIncidents ? [{ id: 'incidents', label: ct('coverage.HospitalizationIncident'), value: ct('review.noIncidents') }] : []),
          { id: 'result', label: ct('review.result'), value: validation.value ? ct(`review.results.${validation.value.result}`) : null },
        ])}
      </div>

      <ReadinessPanel validation={validation} />

      {update ? (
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
      <TextareaWithCounter
        id="reviewNotes"
        label={ct('review.notes')}
        maxLength={RecordLimits.Notes}
        rows={3}
        value={review.notes}
        onChange={(notes) => onReview({ ...review, notes })}
      />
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

function ReadinessPanel({ validation }: { validation: KeptValidation }) {
  const { value, busy, error, retry } = validation
  const unknown = ct(busy ? 'review.checking' : 'review.unknown')
  return (
    <KeyValueCard
      className="record-wizard__readiness"
      title={ct(!value ? 'review.readinessTitle' : value.result === 'fail' ? 'review.notReady' : 'review.ready')}
      titleIcon={value?.result === 'fail' ? <ShieldCheck size={18} aria-hidden="true" /> : <ClipboardCheck size={18} aria-hidden="true" />}
      emptyValue={unknown}
      rows={[
        { id: 'result', label: ct('review.result'), value: value ? <StatusBadge label={ct(`review.results.${value.result}`)} tone={LEVEL_TONES[value.result] ?? 'neutral'} /> : null },
        { id: 'completeness', label: ct('review.completeness'), value: value ? `${value.completeness}%` : null },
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
      footer={
        error ? (
          <>
            <p role="alert">{ct('problems.failed', { message: error })}</p>
            <button type="button" className="button button--small" onClick={retry}>
              {rt('retry')}
            </button>
          </>
        ) : value?.result === 'fail' ? (
          <p>{ct('review.fixFirst')}</p>
        ) : (
          <p>{ct('review.willCreate')}</p>
        )
      }
    />
  )
}
