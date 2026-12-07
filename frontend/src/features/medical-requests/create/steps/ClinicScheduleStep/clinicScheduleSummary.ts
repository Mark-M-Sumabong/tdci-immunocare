import { t } from '../../../../../i18n/i18n.ts'
import { formatDate, formatTime } from '../../format.ts'
import type { MedicalRequestForm } from '../../wizard/MedicalRequestFormContext.ts'
import type { SummaryRow } from '../../wizard/wizardConfig.ts'

/** Step 3's rows in the Request Summary, as the choices are made. */
export function clinicScheduleSummary({ values }: MedicalRequestForm): SummaryRow[] {
  const empty = t('medicalRequests.create.summary.empty')
  const { clinic, appointmentDate, appointmentStartTime } = values
  const appointment =
    appointmentDate && appointmentStartTime
      ? t('medicalRequests.create.clinicSchedule.selected.dateTime', { date: formatDate(appointmentDate), time: formatTime(appointmentStartTime) })
      : appointmentDate
        ? formatDate(appointmentDate)
        : empty

  return [
    { label: t('medicalRequests.create.summary.clinic'), value: clinic ? `${clinic.name}, ${clinic.city}` : empty },
    { label: t('medicalRequests.create.summary.appointment'), value: appointment },
  ]
}
