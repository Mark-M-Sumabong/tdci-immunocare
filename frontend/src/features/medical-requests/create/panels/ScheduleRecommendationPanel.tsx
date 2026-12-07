import { useEffect, useState } from 'react'
import { CalendarClock, Check, CircleCheck, CircleX, Sparkles } from 'lucide-react'
import { monthOf } from '../../../../components/calendar/calendarDates.ts'
import { Panel } from '../../../../components/Panel.tsx'
import { t } from '../../../../i18n/i18n.ts'
import type { ScheduleRecommendation } from '../../types/medicalRequest.ts'
import { formatDate, formatTime } from '../format.ts'
import { useMedicalRequestForm } from '../wizard/MedicalRequestFormContext.ts'

/** The recommendation as loaded for one saved version of the draft; shown only while that version is current. */
type Loaded = { key: string; recommendation: ScheduleRecommendation | null }

/**
 * "AI Assist – Schedule Optimization" (Step 3's rail panel): checks of the draft's saved schedule and, when a better
 * slot exists, the suggestion with "Apply suggestion" (which fills in the clinic, date and time; Next or Save as
 * Draft then saves them). It reads the saved draft, so it is asked again after each save.
 * TODO(recommendations): the API answers with fixed rules for now.
 */
export function ScheduleRecommendationPanel() {
  const { values, setValue, draft, services, clinicSchedule } = useMedicalRequestForm()
  const draftId = draft?.id ?? null
  const version = draft?.version ?? null
  const key = draftId !== null ? `${draftId}:${version}` : null
  const [loaded, setLoaded] = useState<Loaded | null>(null)

  useEffect(() => {
    if (draftId === null) {
      return
    }
    const controller = new AbortController()
    const requestKey = `${draftId}:${version}`
    services.recommendations.schedule(draftId, controller.signal).then(
      (recommendation) => setLoaded({ key: requestKey, recommendation }),
      () => {
        if (!controller.signal.aborted) {
          setLoaded({ key: requestKey, recommendation: null })
        }
      },
    )
    return () => controller.abort()
  }, [services, draftId, version])

  const current = loaded !== null && loaded.key === key ? loaded : null
  const recommendation = current?.recommendation ?? null
  const suggestion = recommendation?.suggestion ?? null
  const applied =
    suggestion !== null &&
    values.clinic?.id === suggestion.clinic.id &&
    values.appointmentDate === suggestion.date &&
    values.appointmentStartTime === suggestion.startTime

  const apply = () => {
    if (!suggestion) {
      return
    }
    if (values.clinic?.id !== suggestion.clinic.id) {
      setValue('clinic', suggestion.clinic)
    }
    setValue('appointmentDate', suggestion.date)
    setValue('appointmentStartTime', suggestion.startTime)
    clinicSchedule.setScheduleNotice(null)
    clinicSchedule.setCalendarMonth(monthOf(suggestion.date))
  }

  const noSchedule = recommendation !== null && recommendation.checks.length === 0

  return (
    <Panel
      title={t('medicalRequests.create.clinicSchedule.recommendation.title')}
      icon={<Sparkles size={16} aria-hidden="true" />}
      className="ai-assist schedule-recommendation"
    >
      <div aria-live="polite">
        {key === null ? (
          <p className="ai-assist__empty">{t('medicalRequests.create.clinicSchedule.recommendation.saveFirst')}</p>
        ) : current === null ? (
          <p className="ai-assist__empty">{t('medicalRequests.create.clinicSchedule.recommendation.loading')}</p>
        ) : recommendation === null ? (
          <p className="ai-assist__empty">{t('medicalRequests.create.clinicSchedule.recommendation.failed')}</p>
        ) : (
          <>
            <p className={`schedule-recommendation__verdict${recommendation.optimal ? ' schedule-recommendation__verdict--ok' : ''}`}>
              {noSchedule
                ? t('medicalRequests.create.clinicSchedule.recommendation.noSchedule')
                : recommendation.optimal
                  ? t('medicalRequests.create.clinicSchedule.recommendation.optimal')
                  : t('medicalRequests.create.clinicSchedule.recommendation.notOptimal')}
            </p>
            {!noSchedule ? <p className="ai-assist__basis">{t('medicalRequests.create.clinicSchedule.recommendation.basedOnSaved')}</p> : null}
            {recommendation.checks.length > 0 ? (
              <ul className="ai-assist__items">
                {recommendation.checks.map((check) => (
                  <li key={check.code} className={`ai-assist__item${check.ok ? '' : ' schedule-recommendation__check--failed'}`}>
                    {check.ok ? <CircleCheck size={16} aria-hidden="true" /> : <CircleX size={16} aria-hidden="true" />}
                    <span>
                      {check.text}
                      <span className="visually-hidden">
                        {' '}
                        ({t(check.ok ? 'medicalRequests.create.clinicSchedule.recommendation.met' : 'medicalRequests.create.clinicSchedule.recommendation.notMet')})
                      </span>
                    </span>
                  </li>
                ))}
              </ul>
            ) : null}
            {suggestion ? (
              <div className="schedule-recommendation__suggestion">
                <p className="package-recommendation__label">{t('medicalRequests.create.clinicSchedule.recommendation.suggested')}</p>
                <p className="schedule-recommendation__slot">
                  <CalendarClock size={16} aria-hidden="true" />
                  <span>
                    <strong>{suggestion.clinic.name}</strong>
                    <br />
                    {t('medicalRequests.create.clinicSchedule.selected.dateTime', {
                      date: formatDate(suggestion.date),
                      time: formatTime(suggestion.startTime),
                    })}
                  </span>
                </p>
                {suggestion.explanation ? <p className="ai-assist__basis">{suggestion.explanation}</p> : null}
                <button type="button" className="button button--primary package-recommendation__apply" onClick={apply} disabled={applied}>
                  {applied ? <Check size={16} aria-hidden="true" /> : <Sparkles size={16} aria-hidden="true" />}
                  {applied
                    ? t('medicalRequests.create.clinicSchedule.recommendation.applied')
                    : t('medicalRequests.create.clinicSchedule.recommendation.apply')}
                </button>
              </div>
            ) : !recommendation.optimal && !noSchedule ? (
              <p className="ai-assist__empty">{t('medicalRequests.create.clinicSchedule.recommendation.none')}</p>
            ) : null}
          </>
        )}
      </div>
    </Panel>
  )
}
