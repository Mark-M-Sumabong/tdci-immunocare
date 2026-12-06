import { useEffect, useState } from 'react'
import { Check, Package, Sparkles } from 'lucide-react'
import { ChecklistGrid } from '../../../../components/ChecklistGrid.tsx'
import { Panel } from '../../../../components/Panel.tsx'
import { t } from '../../../../i18n/i18n.ts'
import type { PackageRecommendation } from '../../types/medicalRequest.ts'
import { useMedicalRequestForm } from '../wizard/MedicalRequestFormContext.ts'

/** The recommendation as loaded for one crew member, purpose and deployment; shown only while those are current. */
type Loaded = { key: string; recommendation: PackageRecommendation | null }

/**
 * "AI Insights – Package Recommendation" (Step 2's rail panel): the package recommended for the crew member, purpose
 * and deployment, why, and its highlights. "Apply recommendation" selects the package and its services (keeping any
 * other services already chosen). TODO(recommendations): the API answers with fixed rules per purpose for now.
 */
export function PackageRecommendationPanel() {
  const { values, setValue, lookups, services, serviceCoverage } = useMedicalRequestForm()
  const crewMemberId = values.crewMember?.id ?? null
  const purposeId = values.purposeId
  const deploymentId = values.deploymentId
  const key = crewMemberId !== null && purposeId !== null ? `${crewMemberId}:${purposeId}:${deploymentId ?? ''}` : null
  const [loaded, setLoaded] = useState<Loaded | null>(null)

  useEffect(() => {
    if (crewMemberId === null || purposeId === null) {
      return
    }
    const controller = new AbortController()
    const requestKey = `${crewMemberId}:${purposeId}:${deploymentId ?? ''}`
    services.recommendations.package(crewMemberId, purposeId, deploymentId, controller.signal).then(
      (recommendation) => setLoaded({ key: requestKey, recommendation }),
      () => {
        if (!controller.signal.aborted) {
          setLoaded({ key: requestKey, recommendation: null })
        }
      },
    )
    return () => controller.abort()
  }, [services, crewMemberId, purposeId, deploymentId])

  const current = loaded !== null && loaded.key === key ? loaded : null
  const recommendation = current?.recommendation ?? null
  const recommended = recommendation?.package ?? null
  const applied =
    recommended !== null &&
    values.package?.id === recommended.id &&
    (recommendation?.serviceTypeIds ?? []).every((id) => values.serviceTypeIds.includes(id))

  const apply = () => {
    if (!recommendation || !recommended) {
      return
    }
    const wanted = new Set([...values.serviceTypeIds, ...recommendation.serviceTypeIds])
    // In the order of the service cards (any id the list doesn't know goes last).
    const ordered = lookups.serviceTypes.map((s) => s.id).filter((id) => wanted.has(id))
    const rest = [...wanted].filter((id) => !ordered.includes(id))
    setValue('serviceTypeIds', [...ordered, ...rest])
    setValue('package', recommended)
    serviceCoverage.dismissPackageNotice()
  }

  return (
    <Panel
      title={t('medicalRequests.create.serviceCoverage.recommendation.title')}
      icon={<Sparkles size={16} aria-hidden="true" />}
      className="ai-assist package-recommendation"
    >
      <div aria-live="polite">
        {key === null ? (
          <p className="ai-assist__empty">{t('medicalRequests.create.serviceCoverage.recommendation.empty')}</p>
        ) : current === null ? (
          <p className="ai-assist__empty">{t('medicalRequests.create.serviceCoverage.recommendation.loading')}</p>
        ) : recommendation === null ? (
          <p className="ai-assist__empty">{t('medicalRequests.create.serviceCoverage.recommendation.failed')}</p>
        ) : recommended === null ? (
          <p className="ai-assist__empty">{t('medicalRequests.create.serviceCoverage.recommendation.none')}</p>
        ) : (
          <>
            <p className="package-recommendation__label">{t('medicalRequests.create.serviceCoverage.recommendation.recommended')}</p>
            <p className="package-recommendation__name">
              <Package size={16} aria-hidden="true" />
              {recommended.name}
            </p>
            {recommendation.explanation ? <p className="ai-assist__basis">{recommendation.explanation}</p> : null}
            <ChecklistGrid
              columns={1}
              label={t('medicalRequests.create.serviceCoverage.recommendation.title')}
              items={recommendation.highlights.map((h) => ({ id: h.code, label: h.text }))}
            />
            <button type="button" className="button button--primary package-recommendation__apply" onClick={apply} disabled={applied}>
              {applied ? <Check size={16} aria-hidden="true" /> : <Sparkles size={16} aria-hidden="true" />}
              {applied
                ? t('medicalRequests.create.serviceCoverage.recommendation.applied')
                : t('medicalRequests.create.serviceCoverage.recommendation.apply')}
            </button>
          </>
        )}
      </div>
    </Panel>
  )
}
