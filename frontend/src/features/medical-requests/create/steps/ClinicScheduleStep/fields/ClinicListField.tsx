import { useEffect, useId, useState } from 'react'
import { BadgeCheck, CircleAlert, Info, MapPin, Search, X } from 'lucide-react'
import { FilterPopover } from '../../../../../../components/FilterPopover.tsx'
import { SelectField } from '../../../../../../components/form/SelectField.tsx'
import { t } from '../../../../../../i18n/i18n.ts'
import { describeProblem } from '../../../../services/http.ts'
import { FieldKey, type ClinicOption, type ClinicPage } from '../../../../types/medicalRequest.ts'
import { firstError } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../../RequestDetailsStep/requestDetailsSchema.ts'
import { ClinicDetailsPanel } from './ClinicDetailsPanel.tsx'

/** How long typing must pause before the list is searched again. */
const SEARCH_DELAY_MS = 300

/** The list as loaded for one query (search, filters, services and package); shown only while that query is current. */
type Loaded = {
  key: string
  items: ClinicOption[]
  page: number
  hasMore: boolean
  filters: ClinicPage['filters']
  error: string | null
  loadingMore: boolean
}

/**
 * "Select Accredited Clinic": the active, accredited clinics that offer every service chosen on Step 2 (and the
 * package's), searched as the user types (after a short pause; an older search still loading is cancelled) and
 * filtered by city and accreditation. Each card is a native radio named after the field, so the keyboard and screen
 * readers treat the list as one choice. Choosing another clinic clears the date and time, with a notice.
 */
export function ClinicListField() {
  const { values, setValue, errors, services, clinicSchedule } = useMedicalRequestForm()
  const { search, setSearch, scheduleNotice, setScheduleNotice, setCalendarMonth } = clinicSchedule
  const [detailsId, setDetailsId] = useState<number | null>(null)
  const [loaded, setLoaded] = useState<Loaded | null>(null)
  const legendId = useId()
  const errorId = useId()

  const serviceTypeIds = values.serviceTypeIds
  const packageId = values.package?.id ?? null
  const noServices = serviceTypeIds.length === 0
  const key = JSON.stringify([search.text.trim(), search.city, search.accreditation, serviceTypeIds, packageId])

  useEffect(() => {
    if (serviceTypeIds.length === 0) {
      return
    }
    const controller = new AbortController()
    const requestKey = JSON.stringify([search.text.trim(), search.city, search.accreditation, serviceTypeIds, packageId])
    const timer = window.setTimeout(() => {
      services.lookups
        .clinics(
          { search: search.text.trim(), city: search.city, accreditation: search.accreditation, serviceTypeIds, packageId, page: 1 },
          controller.signal,
        )
        .then(
          (page) =>
            setLoaded({ key: requestKey, items: page.items, page: page.page, hasMore: page.hasMore, filters: page.filters, error: null, loadingMore: false }),
          (error: unknown) => {
            if (!controller.signal.aborted) {
              setLoaded({ key: requestKey, items: [], page: 1, hasMore: false, filters: { cities: [], accreditations: [] }, error: describeProblem(error), loadingMore: false })
            }
          },
        )
    }, SEARCH_DELAY_MS)
    return () => {
      window.clearTimeout(timer)
      controller.abort()
    }
  }, [services, search.text, search.city, search.accreditation, serviceTypeIds, packageId])

  const current = loaded !== null && loaded.key === key ? loaded : null

  const loadMore = () => {
    if (!current || !current.hasMore || current.loadingMore) {
      return
    }
    const requestKey = current.key
    const nextPage = current.page + 1
    setLoaded({ ...current, loadingMore: true })
    services.lookups
      .clinics({ search: search.text.trim(), city: search.city, accreditation: search.accreditation, serviceTypeIds, packageId, page: nextPage })
      .then(
        (page) =>
          setLoaded((previous) =>
            previous && previous.key === requestKey
              ? { ...previous, items: [...previous.items, ...page.items], page: page.page, hasMore: page.hasMore, loadingMore: false }
              : previous,
          ),
        (error: unknown) =>
          setLoaded((previous) =>
            previous && previous.key === requestKey ? { ...previous, error: describeProblem(error), loadingMore: false } : previous,
          ),
      )
  }

  const choose = (clinic: { id: number; name: string; city: string }) => {
    if (values.clinic?.id === clinic.id) {
      return
    }
    if (values.appointmentDate || values.appointmentStartTime) {
      setValue('appointmentDate', '')
      setValue('appointmentStartTime', '')
      setScheduleNotice(t('medicalRequests.create.clinicSchedule.clinics.changed'))
    }
    setValue('clinic', { id: clinic.id, name: clinic.name, city: clinic.city })
    setCalendarMonth(null)
  }

  const activeFilters = (search.city ? 1 : 0) + (search.accreditation ? 1 : 0)
  const filtered = search.text.trim() !== '' || activeFilters > 0
  const error = firstError(errors, FieldKey.ClinicId)
  const items = current?.items ?? []
  // Keep the chosen clinic choosable (and focusable) while the list loads or a search hides it.
  const chosenHidden = values.clinic !== null && !items.some((c) => c.id === values.clinic?.id)

  const status = noServices
    ? t('medicalRequests.create.clinicSchedule.clinics.chooseServicesFirst')
    : current === null
      ? t('medicalRequests.create.clinicSchedule.clinics.loading')
      : current.error && items.length === 0
        ? t('medicalRequests.create.clinicSchedule.clinics.failed', { message: current.error })
        : items.length === 0
          ? t(filtered ? 'medicalRequests.create.clinicSchedule.clinics.noMatch' : 'medicalRequests.create.clinicSchedule.clinics.none')
          : t('medicalRequests.create.clinicSchedule.clinics.shown', { count: items.length })

  return (
    <div className={`clinic-list${detailsId !== null ? ' clinic-list--with-details' : ''}`}>
      <div className="clinic-list__main">
        <div className="clinic-list__toolbar">
          <label className="clinic-list__search">
            <span className="visually-hidden">{t('medicalRequests.create.clinicSchedule.clinics.searchLabel')}</span>
            <Search size={16} aria-hidden="true" />
            <input
              type="search"
              value={search.text}
              placeholder={t('medicalRequests.create.clinicSchedule.clinics.searchPlaceholder')}
              onChange={(event) => setSearch({ ...search, text: event.target.value })}
              disabled={noServices}
            />
          </label>
          <FilterPopover
            label={t('medicalRequests.create.clinicSchedule.filters.button')}
            title={t('medicalRequests.create.clinicSchedule.filters.title')}
            activeCount={activeFilters}
            activeCountText={t('medicalRequests.create.clinicSchedule.filters.active', { count: activeFilters })}
            onClear={() => setSearch({ ...search, city: null, accreditation: null })}
            clearLabel={t('medicalRequests.create.clinicSchedule.filters.clear')}
            doneLabel={t('medicalRequests.create.clinicSchedule.filters.done')}
          >
            <SelectField
              id="mr-clinic-filter-city"
              label={t('medicalRequests.create.clinicSchedule.filters.city')}
              placeholder={t('medicalRequests.create.clinicSchedule.filters.anyCity')}
              options={withChosen(current?.filters.cities ?? [], search.city).map((city) => ({ value: city, label: city }))}
              value={search.city ?? ''}
              onChange={(value) => setSearch({ ...search, city: value || null })}
            />
            <SelectField
              id="mr-clinic-filter-accreditation"
              label={t('medicalRequests.create.clinicSchedule.filters.accreditation')}
              placeholder={t('medicalRequests.create.clinicSchedule.filters.anyAccreditation')}
              options={withChosen((current?.filters.accreditations ?? []).map((a) => a.code), search.accreditation).map((code) => ({
                value: code,
                label: current?.filters.accreditations.find((a) => a.code === code)?.name ?? code,
              }))}
              value={search.accreditation ?? ''}
              onChange={(value) => setSearch({ ...search, accreditation: value || null })}
            />
          </FilterPopover>
        </div>

        {scheduleNotice ? (
          <p className="clinic-schedule__notice" role="status">
            <Info size={16} aria-hidden="true" />
            <span>{scheduleNotice}</span>
            <button
              type="button"
              className="clinic-schedule__notice-close"
              aria-label={t('medicalRequests.create.clinicSchedule.clinics.dismiss')}
              onClick={() => setScheduleNotice(null)}
            >
              <X size={14} aria-hidden="true" />
            </button>
          </p>
        ) : null}

        <fieldset className="clinic-list__group" aria-describedby={error ? errorId : undefined}>
          <legend id={legendId} className="field__label clinic-list__legend">
            {t('medicalRequests.create.clinicSchedule.clinics.label')}
            <span className="field__required" aria-hidden="true">
              {' '}*
            </span>
            <span className="visually-hidden"> ({t('medicalRequests.create.details.requiredText')})</span>
          </legend>
          <p className="clinic-list__status" aria-live="polite">
            {status}
          </p>
          <ul className="clinic-list__cards">
            {chosenHidden && values.clinic ? (
              <ClinicCard
                clinic={{ ...values.clinic, accredited: false, accreditations: [], serviceTypes: [] }}
                checked
                onChoose={() => undefined}
                onDetails={() => setDetailsId(values.clinic?.id ?? null)}
                invalid={Boolean(error)}
              />
            ) : null}
            {items.map((clinic) => (
              <ClinicCard
                key={clinic.id}
                clinic={clinic}
                checked={values.clinic?.id === clinic.id}
                onChoose={() => choose(clinic)}
                onDetails={() => setDetailsId(clinic.id)}
                invalid={Boolean(error)}
              />
            ))}
          </ul>
          {current?.hasMore ? (
            <button type="button" className="button clinic-list__more" onClick={loadMore} disabled={current.loadingMore}>
              {t('medicalRequests.create.clinicSchedule.clinics.loadMore')}
            </button>
          ) : null}
          {current?.error && items.length > 0 ? (
            <p className="clinic-list__status">{t('medicalRequests.create.clinicSchedule.clinics.failed', { message: current.error })}</p>
          ) : null}
          {error ? (
            <p id={errorId} className="field__error">
              <CircleAlert size={14} aria-hidden="true" />
              {error}
            </p>
          ) : null}
        </fieldset>
      </div>

      {detailsId !== null ? (
        <ClinicDetailsPanel
          clinicId={detailsId}
          selected={values.clinic?.id === detailsId}
          onSelect={(clinic) => {
            choose(clinic)
            setDetailsId(null)
          }}
          onClose={() => setDetailsId(null)}
        />
      ) : null}
    </div>
  )
}

/** The filter's options, with the chosen one kept even when the current list doesn't include it. */
function withChosen(options: readonly string[], chosen: string | null): string[] {
  return chosen && !options.includes(chosen) ? [chosen, ...options] : [...options]
}

type ClinicCardProps = {
  clinic: ClinicOption
  checked: boolean
  onChoose: () => void
  onDetails: () => void
  invalid: boolean
}

function ClinicCard({ clinic, checked, onChoose, onDetails, invalid }: ClinicCardProps) {
  const id = `${fieldControlId(FieldKey.ClinicId)}-${clinic.id}`
  return (
    <li className={`clinic-card${checked ? ' clinic-card--checked' : ''}`}>
      <input
        id={id}
        type="radio"
        className="clinic-card__radio"
        name={fieldControlId(FieldKey.ClinicId)}
        value={clinic.id}
        checked={checked}
        onChange={onChoose}
        aria-invalid={invalid || undefined}
      />
      <label htmlFor={id} className="clinic-card__body">
        <span className="clinic-card__name">{clinic.name}</span>
        <span className="clinic-card__city">
          <MapPin size={14} aria-hidden="true" />
          {clinic.city}
        </span>
        {clinic.accredited || clinic.accreditations.length > 0 ? (
          <span className="clinic-card__tags">
            {clinic.accredited ? (
              <span className="clinic-card__tag clinic-card__tag--accredited">
                <BadgeCheck size={12} aria-hidden="true" />
                {t('medicalRequests.create.clinicSchedule.clinics.accredited')}
              </span>
            ) : null}
            {clinic.accreditations.map((a) => (
              <span key={a.code} className="clinic-card__tag" title={a.name}>
                {a.code}
              </span>
            ))}
          </span>
        ) : null}
        {clinic.serviceTypes.length > 0 ? (
          <span className="clinic-card__services">{clinic.serviceTypes.map((s) => s.name).join(' · ')}</span>
        ) : null}
      </label>
      <button
        type="button"
        className="button button--small clinic-card__details"
        onClick={onDetails}
        aria-label={t('medicalRequests.create.clinicSchedule.clinics.detailsOf', { name: clinic.name })}
      >
        {t('medicalRequests.create.clinicSchedule.clinics.details')}
      </button>
    </li>
  )
}
