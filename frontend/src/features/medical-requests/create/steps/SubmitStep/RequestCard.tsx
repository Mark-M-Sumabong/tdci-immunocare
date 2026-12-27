import { useId } from 'react'
import { CopyableValue } from '../../../../../components/feedback/CopyableValue.tsx'
import { StatusBadge } from '../../../../../components/feedback/StatusBadge.tsx'
import { t } from '../../../../../i18n/i18n.ts'
import { statusLabel, statusTone } from '../../../statusConfig.ts'
import type { SubmissionConfirmation } from '../../../types/medicalRequest.ts'
import { formatDateWithWeekday, formatMoment, formatTime } from '../../format.ts'

/** "Company Covered", or "Partially Covered (Company 70% · Crew 30%)". */
function coverageText(coverage: SubmissionConfirmation['coverage']): string {
  if (coverage === null) {
    return t('medicalRequests.create.summary.empty')
  }
  const share = coverage.companySharePercent
  return coverage.type === 'PartiallyCovered' && share !== null
    ? t('medicalRequests.create.summary.partialShare', { company: share, crew: 100 - share })
    : t(`medicalRequests.create.serviceCoverage.coverage.${coverage.type}.label`)
}

/** The submitted request (section 14.2, state 2): its final ID with a copy button, the key details and the status. */
export function RequestCard({ request }: { request: SubmissionConfirmation }) {
  const headingId = useId()
  const empty = t('medicalRequests.create.summary.empty')
  const text = (key: string) => t(`medicalRequests.create.submit.card.${key}`)
  // The display name already ends with the crew ID.
  const crew = request.crewMember.displayName || request.crewMember.employeeNumber
  const services = request.services.map((service) => service.name).join(', ')
  const appointment = request.appointment
    ? t('medicalRequests.create.submit.card.appointmentValue', {
        date: formatDateWithWeekday(request.appointment.date),
        time: formatTime(request.appointment.startTime),
      })
    : empty

  const rows: { label: string; value: string }[] = [
    { label: text('crew'), value: crew || empty },
    { label: text('servicePurpose'), value: `${services || empty} / ${request.purpose.name}` },
    { label: text('package'), value: request.package?.name ?? empty },
    { label: text('clinic'), value: request.clinic ? `${request.clinic.name}, ${request.clinic.city}` : empty },
    { label: text('appointment'), value: appointment },
    { label: text('coverage'), value: coverageText(request.coverage) },
    { label: text('submittedAt'), value: request.submittedAt ? formatMoment(request.submittedAt) : empty },
    { label: text('draftNumber'), value: request.draftNumber },
  ]

  return (
    <section className="request-card" aria-labelledby={headingId}>
      <header className="request-card__header">
        <div className="request-card__id">
          <h3 id={headingId} className="request-card__label">
            {text('requestId')}
          </h3>
          <CopyableValue
            className="request-card__number"
            value={request.requestNumber}
            copyLabel={t('medicalRequests.create.submit.card.copy', { number: request.requestNumber })}
            copiedLabel={text('copied')}
            failedLabel={text('copyFailed')}
          />
        </div>
        <StatusBadge label={statusLabel(request.status)} tone={statusTone(request.status)} prefix={text('statusPrefix')} />
      </header>
      <dl className="request-card__list">
        {rows.map(({ label, value }) => (
          <div key={label} className="request-card__row">
            <dt>{label}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
    </section>
  )
}
