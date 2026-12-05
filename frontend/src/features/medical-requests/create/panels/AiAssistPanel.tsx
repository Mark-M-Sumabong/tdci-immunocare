import { useEffect, useState } from 'react'
import { CircleCheck, Package, Sparkles } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { t } from '../../../../i18n/i18n.ts'
import type { Recommendation } from '../../types/medicalRequest.ts'
import { useMedicalRequestForm } from '../wizard/MedicalRequestFormContext.ts'

/** Recommendations as loaded for one crew member and purpose; shown only while those are still the chosen ones. */
type Loaded = { key: string; recommendation: Recommendation | null; failed: boolean }

/**
 * "AI Assist – ImmunoCare": recommendations for the chosen crew member and purpose. TODO(recommendations): the API
 * answers with fixed rules per purpose for now. Each line shows the API's text, which carries specifics (e.g. the
 * turnaround days); its code is kept for when other languages need their own text.
 */
export function AiAssistPanel() {
  const { values, services } = useMedicalRequestForm()
  const crewMemberId = values.crewMember?.id ?? null
  const purposeId = values.purposeId
  const key = crewMemberId !== null && purposeId !== null ? `${crewMemberId}:${purposeId}` : null
  const [loaded, setLoaded] = useState<Loaded | null>(null)

  useEffect(() => {
    if (crewMemberId === null || purposeId === null) {
      return
    }
    const controller = new AbortController()
    const requestKey = `${crewMemberId}:${purposeId}`
    services.recommendations.get(crewMemberId, purposeId, controller.signal).then(
      (recommendation) => setLoaded({ key: requestKey, recommendation, failed: false }),
      () => {
        if (!controller.signal.aborted) {
          setLoaded({ key: requestKey, recommendation: null, failed: true })
        }
      },
    )
    return () => controller.abort()
  }, [services, crewMemberId, purposeId])

  const current = loaded !== null && loaded.key === key ? loaded : null

  return (
    <Panel title={t('medicalRequests.create.ai.title')} icon={<Sparkles size={16} aria-hidden="true" />} className="ai-assist">
      <div aria-live="polite">
        {key === null ? (
          <p className="ai-assist__empty">{t('medicalRequests.create.ai.empty')}</p>
        ) : current === null ? (
          <p className="ai-assist__empty">{t('medicalRequests.create.ai.loading')}</p>
        ) : current.failed || !current.recommendation ? (
          <p className="ai-assist__empty">{t('medicalRequests.create.ai.failed')}</p>
        ) : current.recommendation.items.length === 0 ? (
          <p className="ai-assist__empty">{t('medicalRequests.create.ai.none')}</p>
        ) : (
          <>
            <p className="ai-assist__basis">{current.recommendation.basis}</p>
            <ul className="ai-assist__items">
              {current.recommendation.items.map((item) => (
                <li key={item.code} className="ai-assist__item">
                  <CircleCheck size={16} aria-hidden="true" />
                  {item.text}
                </li>
              ))}
            </ul>
            <button
              type="button"
              className="button ai-assist__package"
              disabled={!current.recommendation.packageAvailable}
              aria-describedby={current.recommendation.packageAvailable ? undefined : 'ai-assist-package-later'}
            >
              <Package size={16} aria-hidden="true" />
              {t('medicalRequests.create.ai.viewPackage')}
            </button>
            {current.recommendation.packageAvailable ? null : (
              <p id="ai-assist-package-later" className="ai-assist__note">
                {t('medicalRequests.create.ai.packageLater')}
              </p>
            )}
          </>
        )}
      </div>
    </Panel>
  )
}
