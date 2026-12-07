import { useId } from 'react'
import { Pencil } from 'lucide-react'
import { t } from '../../../../../i18n/i18n.ts'
import { useMedicalRequestForm } from '../../wizard/MedicalRequestFormContext.ts'
import type { SummaryRow } from '../../wizard/wizardConfig.ts'
import { clinicScheduleSummary } from '../ClinicScheduleStep/clinicScheduleSummary.ts'
import { requestDetailsSummary } from '../RequestDetailsStep/requestDetailsSummary.ts'
import { serviceCoverageSummary } from '../ServiceCoverageStep/serviceCoverageSummary.ts'

export type ReviewGroupProps = {
  title: string
  rows: SummaryRow[]
  /** Opens the step that edits this group. */
  onEdit: () => void
  disabled: boolean
}

export function ReviewGroup({ title, rows, onEdit, disabled }: ReviewGroupProps) {
  const headingId = useId()
  return (
    <section className="review-group" aria-labelledby={headingId}>
      <header className="review-group__header">
        <h4 id={headingId} className="review-group__title">
          {title}
        </h4>
        <button
          type="button"
          className="review-attach__link"
          onClick={onEdit}
          disabled={disabled}
          aria-label={t('medicalRequests.create.reviewAttach.review.editGroup', { group: title })}
        >
          <Pencil size={14} aria-hidden="true" />
          {t('medicalRequests.create.reviewAttach.review.edit')}
        </button>
      </header>
      <dl className="review-group__list">
        {rows.map(({ label, value }) => (
          <div key={label} className="review-group__row">
            <dt>{label}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
    </section>
  )
}

type ReviewSummaryProps = {
  goToStep: (stepId: string) => void
  disabled: boolean
}

/**
 * The saved request, read-only, in three groups with an Edit link each (section 13.4). The rows are the Request
 * Summary's, except that the services and the purpose share one row, as in the mockup.
 */
export function ReviewSummary({ goToStep, disabled }: ReviewSummaryProps) {
  const form = useMedicalRequestForm()
  const details = requestDetailsSummary(form)
  const purpose = details.find((row) => row.key === 'purpose')
  const coverage = serviceCoverageSummary(form).map((row) =>
    row.key === 'services'
      ? { label: t('medicalRequests.create.reviewAttach.review.servicePurpose'), value: `${row.value} / ${purpose?.value ?? t('medicalRequests.create.summary.empty')}` }
      : row,
  )

  return (
    <div className="review-attach__review">
      <ReviewGroup
        title={t('medicalRequests.create.steps.requestDetails.label')}
        rows={details.filter((row) => row.key !== 'purpose')}
        onEdit={() => goToStep('request-details')}
        disabled={disabled}
      />
      <ReviewGroup
        title={t('medicalRequests.create.steps.serviceCoverage.label')}
        rows={coverage}
        onEdit={() => goToStep('service-coverage')}
        disabled={disabled}
      />
      <ReviewGroup
        title={t('medicalRequests.create.steps.clinicSchedule.label')}
        rows={clinicScheduleSummary(form)}
        onEdit={() => goToStep('clinic-schedule')}
        disabled={disabled}
      />
    </div>
  )
}
