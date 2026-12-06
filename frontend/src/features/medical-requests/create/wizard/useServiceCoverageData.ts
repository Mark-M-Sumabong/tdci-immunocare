import { useEffect, useRef, useState } from 'react'
import { t } from '../../../../i18n/i18n.ts'
import type { MedicalRequestServices } from '../../services/index.ts'
import { describeProblem } from '../../services/http.ts'
import type { CoverageDefault, PackageOption } from '../../types/medicalRequest.ts'
import type { MedicalRequestValues } from './formModel.ts'
import type { ServiceCoverageData } from './MedicalRequestFormContext.ts'

/** Package options as loaded for one purpose and selection; shown only while those are still the current ones. */
type LoadedPackages = { key: string; items: PackageOption[]; error: string | null }

type LoadedCoverage = { key: string; value: CoverageDefault | null }

/** "purposeId:id,id,…" for the valid-package query, or null when there is nothing to ask (no purpose or services). */
function packageKey(values: MedicalRequestValues): string | null {
  if (values.purposeId === null || values.serviceTypeIds.length === 0) {
    return null
  }
  return `${values.purposeId}:${[...values.serviceTypeIds].sort((a, b) => a - b).join(',')}`
}

/**
 * Step 2's data that follows the form: the packages valid for the selected services and purpose, and the coverage
 * policy default for the crew member and purpose. When a newly loaded list no longer contains the chosen package
 * (the services or the purpose changed), the package is cleared with a notice, as the contract asks (section 11.4).
 */
export function useServiceCoverageData(
  services: MedicalRequestServices,
  values: MedicalRequestValues,
  clearPackageValue: () => void,
): ServiceCoverageData {
  const [loaded, setLoaded] = useState<LoadedPackages | null>(null)
  const [coverage, setCoverage] = useState<LoadedCoverage | null>(null)
  const [packageNotice, setPackageNotice] = useState<string | null>(null)

  // The latest values and callback, for answers that arrive after the values changed again.
  const latest = useRef({ values, clearPackageValue })
  useEffect(() => {
    latest.current = { values, clearPackageValue }
  })

  const clearWithNotice = (name: string) => {
    latest.current.clearPackageValue()
    setPackageNotice(t('medicalRequests.create.serviceCoverage.package.cleared', { name }))
  }

  const key = packageKey(values)
  useEffect(() => {
    if (key === null) {
      return
    }
    const [purpose, ids] = key.split(':')
    const controller = new AbortController()
    services.lookups.packages(ids.split(',').map(Number), Number(purpose), controller.signal).then(
      (items) => {
        setLoaded({ key, items, error: null })
        const current = latest.current.values
        if (current.package && packageKey(current) === key && !items.some((p) => p.id === current.package?.id)) {
          clearWithNotice(current.package.name)
        }
      },
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setLoaded({ key, items: [], error: describeProblem(error) })
        }
      },
    )
    return () => controller.abort()
  }, [services, key])

  const crewMemberId = values.crewMember?.id ?? null
  const coverageKey = crewMemberId !== null && values.purposeId !== null ? `${crewMemberId}:${values.purposeId}` : null
  useEffect(() => {
    if (coverageKey === null) {
      return
    }
    const [crew, purpose] = coverageKey.split(':').map(Number)
    const controller = new AbortController()
    services.lookups.coverageDefault(crew, purpose, controller.signal).then(
      (value) => setCoverage({ key: coverageKey, value }),
      () => {
        if (!controller.signal.aborted) {
          setCoverage({ key: coverageKey, value: null })
        }
      },
    )
    return () => controller.abort()
  }, [services, coverageKey])

  const current = key !== null && loaded?.key === key ? loaded : null
  return {
    packages: current?.items ?? [],
    loadingPackages: key !== null && current === null,
    packagesError: current?.error ?? null,
    packageNotice,
    dismissPackageNotice: () => setPackageNotice(null),
    clearPackage: () => {
      if (values.package) {
        clearWithNotice(values.package.name)
      }
    },
    coverageDefault: coverageKey !== null && coverage?.key === coverageKey ? coverage.value : null,
  }
}
