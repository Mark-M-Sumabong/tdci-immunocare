import { useEffect, useState } from 'react'
import { Check } from 'lucide-react'
import { ChecklistGrid } from '../../../../../../components/ChecklistGrid.tsx'
import { DetailPanel } from '../../../../../../components/DetailPanel.tsx'
import { t } from '../../../../../../i18n/i18n.ts'
import { describeProblem } from '../../../../services/http.ts'
import type { ClinicDetails, ClinicReference } from '../../../../types/medicalRequest.ts'
import { formatTime } from '../../../format.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'

/** The details as loaded for one clinic; shown only while that clinic is the one open. */
type Loaded = { clinicId: number; details: ClinicDetails | null; error: string | null }

type ClinicDetailsPanelProps = {
  clinicId: number
  /** The clinic is the one chosen already. */
  selected: boolean
  onSelect: (clinic: ClinicReference) => void
  onClose: () => void
}

/** A Sunday, so day 0 … 6 of the week can be named in the browser's language. */
const SUNDAY = Date.UTC(2023, 0, 1)
const weekdayFormat = new Intl.DateTimeFormat('en', { weekday: 'long', timeZone: 'UTC' })

/** A clinic's contact details, opening hours, accreditations and services, with "Select this clinic". */
export function ClinicDetailsPanel({ clinicId, selected, onSelect, onClose }: ClinicDetailsPanelProps) {
  const { services } = useMedicalRequestForm()
  const [loaded, setLoaded] = useState<Loaded | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    services.lookups.clinic(clinicId, controller.signal).then(
      (details) => setLoaded({ clinicId, details, error: null }),
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setLoaded({ clinicId, details: null, error: describeProblem(error) })
        }
      },
    )
    return () => controller.abort()
  }, [services, clinicId])

  const current = loaded !== null && loaded.clinicId === clinicId ? loaded : null
  const details = current?.details ?? null

  return (
    <DetailPanel
      title={details?.name ?? t('medicalRequests.create.clinicSchedule.clinicDetails.loading')}
      subtitle={details?.city}
      onClose={onClose}
      closeLabel={t('medicalRequests.create.clinicSchedule.clinicDetails.close')}
      className="clinic-details"
      actions={
        details ? (
          <button
            type="button"
            className="button button--primary"
            disabled={selected}
            onClick={() => onSelect({ id: details.id, name: details.name, city: details.city })}
          >
            {selected ? <Check size={16} aria-hidden="true" /> : null}
            {selected
              ? t('medicalRequests.create.clinicSchedule.clinicDetails.selected')
              : t('medicalRequests.create.clinicSchedule.clinicDetails.select')}
          </button>
        ) : null
      }
    >
      <div aria-live="polite">
        {current === null ? (
          <p className="clinic-details__empty">{t('medicalRequests.create.clinicSchedule.clinicDetails.loading')}</p>
        ) : details === null ? (
          <p className="clinic-details__empty">
            {t('medicalRequests.create.clinicSchedule.clinicDetails.failed', { message: current.error ?? '' })}
          </p>
        ) : (
          <ClinicDetailsBody details={details} />
        )}
      </div>
    </DetailPanel>
  )
}

function ClinicDetailsBody({ details }: { details: ClinicDetails }) {
  const contact: { label: string; value: string }[] = [
    { label: t('medicalRequests.create.clinicSchedule.clinicDetails.address'), value: details.address ?? '' },
    { label: t('medicalRequests.create.clinicSchedule.clinicDetails.phone'), value: details.phone ?? '' },
    { label: t('medicalRequests.create.clinicSchedule.clinicDetails.email'), value: details.email ?? '' },
  ].filter((row) => row.value !== '')

  return (
    <>
      {contact.length > 0 ? (
        <section className="clinic-details__section">
          <h3 className="clinic-details__heading">{t('medicalRequests.create.clinicSchedule.clinicDetails.contact')}</h3>
          <dl className="clinic-details__list">
            {contact.map((row) => (
              <div key={row.label}>
                <dt>{row.label}</dt>
                <dd>{row.value}</dd>
              </div>
            ))}
          </dl>
        </section>
      ) : null}

      <section className="clinic-details__section">
        <h3 className="clinic-details__heading">{t('medicalRequests.create.clinicSchedule.clinicDetails.hours')}</h3>
        <dl className="clinic-details__list">
          {[1, 2, 3, 4, 5, 6, 0].map((day) => {
            const hours = details.hours.filter((h) => h.dayOfWeek === day)
            return (
              <div key={day}>
                <dt>{weekdayFormat.format(new Date(SUNDAY + day * 86_400_000))}</dt>
                <dd>
                  {hours.length === 0
                    ? t('medicalRequests.create.clinicSchedule.clinicDetails.closed')
                    : hours.map((h) => `${formatTime(h.opensAt)} – ${formatTime(h.closesAt)}`).join(', ')}
                </dd>
              </div>
            )
          })}
        </dl>
        <p className="clinic-details__note">
          {t('medicalRequests.create.clinicSchedule.clinicDetails.slotLength', { minutes: details.slotLengthMinutes })}
        </p>
      </section>

      {details.accreditations.length > 0 ? (
        <section className="clinic-details__section">
          <h3 className="clinic-details__heading">{t('medicalRequests.create.clinicSchedule.clinicDetails.accreditations')}</h3>
          <ChecklistGrid
            columns={1}
            label={t('medicalRequests.create.clinicSchedule.clinicDetails.accreditations')}
            items={details.accreditations.map((a) => ({ id: a.code, label: a.name, tag: a.code }))}
          />
        </section>
      ) : null}

      {details.serviceTypes.length > 0 ? (
        <section className="clinic-details__section">
          <h3 className="clinic-details__heading">{t('medicalRequests.create.clinicSchedule.clinicDetails.services')}</h3>
          <ChecklistGrid
            columns={1}
            label={t('medicalRequests.create.clinicSchedule.clinicDetails.services')}
            items={details.serviceTypes.map((s) => ({ id: String(s.id), label: s.name }))}
          />
        </section>
      ) : null}
    </>
  )
}
