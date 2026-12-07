import { t } from '../../../../../i18n/i18n.ts'
import { StepSection } from '../StepSection.tsx'
import { ClinicListField } from './fields/ClinicListField.tsx'
import { ScheduleField } from './fields/ScheduleField.tsx'
import { ScheduleWarnings, SelectedSchedule } from './fields/SelectedSchedule.tsx'
import './ClinicScheduleStep.css'

/**
 * Step 3: the accredited clinic that offers the services chosen on Step 2, then the appointment date and time on the
 * clinic's calendar. The search, filters, calendar month and what was loaded are kept in the form's provider, so
 * going back to Step 2 and forward again keeps them. Warnings come from the API after a save and must be
 * acknowledged before Next (section 12.7).
 */
export function ClinicScheduleStep() {
  return (
    <StepSection title={t('medicalRequests.create.clinicSchedule.title')} description={t('medicalRequests.create.clinicSchedule.description')}>
      <div className="clinic-schedule">
        <ClinicListField />
        <ScheduleField />
        <SelectedSchedule />
        <ScheduleWarnings />
      </div>
    </StepSection>
  )
}
