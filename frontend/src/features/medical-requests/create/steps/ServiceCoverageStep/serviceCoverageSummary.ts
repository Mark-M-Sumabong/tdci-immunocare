import { t } from '../../../../../i18n/i18n.ts'
import { parseShare } from '../../wizard/formModel.ts'
import type { MedicalRequestForm } from '../../wizard/MedicalRequestFormContext.ts'
import type { SummaryRow } from '../../wizard/wizardConfig.ts'

/** Step 2's rows in the Request Summary, as the choices are made. */
export function serviceCoverageSummary({ values, lookups }: MedicalRequestForm): SummaryRow[] {
  const empty = t('medicalRequests.create.summary.empty')
  const serviceNames = lookups.serviceTypes
    .filter((s) => values.serviceTypeIds.includes(s.id))
    .map((s) => (s.requiresOtherText && values.otherServiceText.trim() ? `${s.name}: ${values.otherServiceText.trim()}` : s.name))
  const share = parseShare(values.companySharePercent)
  const coverage =
    values.coverageType === null
      ? empty
      : values.coverageType === 'PartiallyCovered' && share !== null && share >= 1 && share <= 99
        ? t('medicalRequests.create.summary.partialShare', { company: share, crew: 100 - share })
        : t(`medicalRequests.create.serviceCoverage.coverage.${values.coverageType}.label`)

  return [
    { key: 'services', label: t('medicalRequests.create.summary.services'), value: serviceNames.length > 0 ? serviceNames.join(', ') : empty },
    { label: t('medicalRequests.create.summary.package'), value: values.package?.name ?? empty },
    { label: t('medicalRequests.create.summary.coverage'), value: coverage },
  ]
}
