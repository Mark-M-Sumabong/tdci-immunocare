import { useId } from 'react'
import { AlertTriangle, CalendarCheck, CircleAlert } from 'lucide-react'
import { t } from '../../../../../../i18n/i18n.ts'
import { FieldKey } from '../../../../types/medicalRequest.ts'
import { formatDate, formatTime } from '../../../format.ts'
import { firstError } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../../RequestDetailsStep/requestDetailsSchema.ts'

/** "Selected Schedule": the clinic, date and time chosen so far. */
export function SelectedSchedule() {
  const { values } = useMedicalRequestForm()
  const headingId = useId()
  const { clinic, appointmentDate, appointmentStartTime } = values

  return (
    <section className="selected-schedule" aria-labelledby={headingId} aria-live="polite">
      <h3 id={headingId} className="selected-schedule__title">
        <CalendarCheck size={16} aria-hidden="true" />
        {t('medicalRequests.create.clinicSchedule.selected.title')}
      </h3>
      {clinic === null ? (
        <p className="selected-schedule__none">{t('medicalRequests.create.clinicSchedule.selected.none')}</p>
      ) : (
        <dl className="selected-schedule__list">
          <div>
            <dt>{t('medicalRequests.create.clinicSchedule.selected.clinic')}</dt>
            <dd>
              {clinic.name}
              <span className="selected-schedule__city"> · {clinic.city}</span>
            </dd>
          </div>
          <div>
            <dt>{t('medicalRequests.create.clinicSchedule.selected.date')}</dt>
            <dd>{appointmentDate ? formatDate(appointmentDate) : '—'}</dd>
          </div>
          <div>
            <dt>{t('medicalRequests.create.clinicSchedule.selected.time')}</dt>
            <dd>{appointmentStartTime ? formatTime(appointmentStartTime) : t('medicalRequests.create.clinicSchedule.selected.chooseTime')}</dd>
          </div>
        </dl>
      )}
    </section>
  )
}

/**
 * The API's warnings about the schedule last saved or tried (e.g. results due after the target date), with the
 * checkbox that acknowledges them. Next needs it checked; changing the clinic, date or time clears both.
 */
export function ScheduleWarnings() {
  const { values, setValue, errors, clinicSchedule } = useMedicalRequestForm()
  const headingId = useId()
  const errorId = useId()
  const warnings = clinicSchedule.warnings
  if (warnings.length === 0) {
    return null
  }
  const error = firstError(errors, FieldKey.ScheduleWarningsAcknowledged)

  return (
    <section className="schedule-warnings" aria-labelledby={headingId}>
      <h3 id={headingId} className="schedule-warnings__title">
        <AlertTriangle size={16} aria-hidden="true" />
        {t('medicalRequests.create.clinicSchedule.warnings.title')}
      </h3>
      <ul className="schedule-warnings__list">
        {warnings.map((warning) => (
          <li key={warning.code}>{warning.message}</li>
        ))}
      </ul>
      <label className="schedule-warnings__acknowledge">
        <input
          id={fieldControlId(FieldKey.ScheduleWarningsAcknowledged)}
          type="checkbox"
          checked={values.scheduleWarningsAcknowledged}
          onChange={(event) => setValue('scheduleWarningsAcknowledged', event.target.checked)}
          aria-invalid={error ? true : undefined}
          aria-describedby={error ? errorId : undefined}
        />
        <span>{t('medicalRequests.create.clinicSchedule.warnings.acknowledge')}</span>
      </label>
      {error ? (
        <p id={errorId} className="field__error">
          <CircleAlert size={14} aria-hidden="true" />
          {error}
        </p>
      ) : null}
    </section>
  )
}
