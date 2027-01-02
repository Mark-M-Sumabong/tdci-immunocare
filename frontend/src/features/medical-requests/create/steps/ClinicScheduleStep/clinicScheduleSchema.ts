import { t } from '../../../../../i18n/i18n.ts'
import { FieldKey, type FieldErrors, type ScheduleWarning, type ServiceCoverageMode } from '../../../types/medicalRequest.ts'
import type { ClinicScheduleValues } from '../../wizard/formModel.ts'

/**
 * Step 3's checks in the browser (section 12.8), with the API's field keys and messages. `draft` (Save as Draft)
 * checks nothing: what isn't complete is simply not sent. `advance` (Next) needs a clinic, then a date and a time, and the
 * known warnings acknowledged. The API checks the clinic, the calendar and the slot's capacity again, and its errors
 * land on the same fields.
 */
export function validateClinicSchedule(values: ClinicScheduleValues, mode: ServiceCoverageMode, warnings: readonly ScheduleWarning[]): FieldErrors {
  if (mode === 'draft') {
    return {}
  }

  const errors: FieldErrors = {}
  const message = (key: string) => t(`medicalRequests.create.clinicSchedule.validation.${key}`)
  if (values.clinic === null) {
    errors[FieldKey.ClinicId] = [message('chooseClinic')]
  }
  // Without a clinic there is no calendar or time to fill in yet, so only the clinic is asked for.
  if (values.clinic !== null && !values.appointmentDate) {
    errors[FieldKey.AppointmentDate] = [message('chooseDate')]
  }
  if (values.clinic !== null && !values.appointmentStartTime) {
    errors[FieldKey.AppointmentStartTime] = [message('chooseTime')]
  }
  if (warnings.length > 0 && !values.scheduleWarningsAcknowledged) {
    errors[FieldKey.ScheduleWarningsAcknowledged] = [message('acknowledgeWarnings')]
  }
  return errors
}
