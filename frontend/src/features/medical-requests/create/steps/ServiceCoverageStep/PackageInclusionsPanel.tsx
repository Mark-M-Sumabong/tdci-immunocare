import { useEffect, useId, useState } from 'react'
import { ChecklistGrid } from '../../../../../components/ChecklistGrid.tsx'
import { t } from '../../../../../i18n/i18n.ts'
import type { PackageDetails } from '../../../types/medicalRequest.ts'
import { useMedicalRequestForm } from '../../wizard/MedicalRequestFormContext.ts'

/** A package's details as loaded; shown only while that package is still the chosen one. */
type Loaded = { packageId: number; details: PackageDetails | null }

/**
 * "Package Inclusions": what the chosen package includes, from the package itself (not hard-coded), in three columns
 * that become fewer on smaller screens. Inclusions that apply only in some cases are tagged "If required".
 */
export function PackageInclusionsPanel() {
  const { values, services } = useMedicalRequestForm()
  const headingId = useId()
  const packageId = values.package?.id ?? null
  const [loaded, setLoaded] = useState<Loaded | null>(null)

  useEffect(() => {
    if (packageId === null) {
      return
    }
    const controller = new AbortController()
    services.lookups.packageDetails(packageId, controller.signal).then(
      (details) => setLoaded({ packageId, details }),
      () => {
        if (!controller.signal.aborted) {
          setLoaded({ packageId, details: null })
        }
      },
    )
    return () => controller.abort()
  }, [services, packageId])

  if (packageId === null) {
    return null
  }
  const current = loaded?.packageId === packageId ? loaded : null

  return (
    <section className="package-inclusions" aria-labelledby={headingId}>
      <h3 id={headingId} className="package-inclusions__title">
        {t('medicalRequests.create.serviceCoverage.inclusions.title')}
      </h3>
      <div aria-live="polite">
        {current === null ? (
          <p className="package-inclusions__status">{t('medicalRequests.create.serviceCoverage.inclusions.loading')}</p>
        ) : current.details === null ? (
          <p className="package-inclusions__status">{t('medicalRequests.create.serviceCoverage.inclusions.failed')}</p>
        ) : (
          <ChecklistGrid
            labelledBy={headingId}
            columns={3}
            items={current.details.inclusions.map((inclusion, index) => ({
              id: `${index}-${inclusion.name}`,
              label: inclusion.name,
              tag: inclusion.conditional ? t('medicalRequests.create.serviceCoverage.inclusions.conditional') : undefined,
            }))}
          />
        )}
      </div>
    </section>
  )
}
