import { t } from '../../../../../i18n/i18n.ts'
import { formatDate, formatDeployment } from '../../format.ts'
import type { MedicalRequestForm } from '../../wizard/MedicalRequestFormContext.ts'
import type { SummaryRow } from '../../wizard/wizardConfig.ts'

/** Step 1's rows in the Request Summary, as the choices are made. */
export function requestDetailsSummary({ values, lookups }: MedicalRequestForm): SummaryRow[] {
  const empty = t('medicalRequests.create.summary.empty')
  const purpose = lookups.purposes.find((p) => p.id === values.purposeId)
  const unit = lookups.requestingUnits.find((u) => u.id === values.requestingUnitId)
  const deployment = lookups.deployments.find((d) => d.id === values.deploymentId)
  const requestType = values.requestType
    ? values.requestType === 'Other' && values.requestTypeOtherText.trim()
      ? values.requestTypeOtherText.trim()
      : t(`medicalRequests.create.details.requestType.${values.requestType}.label`)
    : empty

  return [
    { label: t('medicalRequests.create.summary.requestType'), value: requestType },
    { label: t('medicalRequests.create.summary.crew'), value: values.crewMember?.displayName ?? empty },
    { key: 'purpose', label: t('medicalRequests.create.summary.purpose'), value: purpose?.name ?? empty },
    { label: t('medicalRequests.create.summary.deployment'), value: deployment ? formatDeployment(deployment) : empty },
    { label: t('medicalRequests.create.summary.priority'), value: t(`medicalRequests.create.details.priority.${values.priority}`) },
    { label: t('medicalRequests.create.summary.requestingUnit'), value: unit?.name ?? empty },
    {
      label: t('medicalRequests.create.summary.targetDate'),
      value: values.targetCompletionDate ? formatDate(values.targetCompletionDate) : empty,
    },
  ]
}
