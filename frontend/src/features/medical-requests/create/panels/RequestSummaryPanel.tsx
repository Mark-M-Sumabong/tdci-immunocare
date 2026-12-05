import { FileText } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { t } from '../../../../i18n/i18n.ts'
import { formatDate, formatDeployment } from '../format.ts'
import { useMedicalRequestForm } from '../wizard/MedicalRequestFormContext.ts'

/** The Request Summary on the right: the request number once saved, and the Step 1 choices as they are made. */
export function RequestSummaryPanel() {
  const { draft, values, lookups } = useMedicalRequestForm()
  const empty = t('medicalRequests.create.summary.empty')
  const purpose = lookups.purposes.find((p) => p.id === values.purposeId)
  const unit = lookups.requestingUnits.find((u) => u.id === values.requestingUnitId)
  const deployment = lookups.deployments.find((d) => d.id === values.deploymentId)
  const requestType = values.requestType
    ? values.requestType === 'Other' && values.requestTypeOtherText.trim()
      ? values.requestTypeOtherText.trim()
      : t(`medicalRequests.create.details.requestType.${values.requestType}.label`)
    : empty

  const rows: [string, string][] = [
    [t('medicalRequests.create.summary.requestNumber'), draft?.requestNumber ?? t('medicalRequests.create.summary.notSaved')],
    [t('medicalRequests.create.summary.status'), draft ? t('medicalRequests.create.summary.statusDraft') : t('medicalRequests.create.summary.statusNew')],
    [t('medicalRequests.create.summary.requestType'), requestType],
    [t('medicalRequests.create.summary.crew'), values.crewMember?.displayName ?? empty],
    [t('medicalRequests.create.summary.purpose'), purpose?.name ?? empty],
    [t('medicalRequests.create.summary.deployment'), deployment ? formatDeployment(deployment) : empty],
    [t('medicalRequests.create.summary.priority'), t(`medicalRequests.create.details.priority.${values.priority}`)],
    [t('medicalRequests.create.summary.requestingUnit'), unit?.name ?? empty],
    [t('medicalRequests.create.summary.targetDate'), values.targetCompletionDate ? formatDate(values.targetCompletionDate) : empty],
  ]

  return (
    <Panel title={t('medicalRequests.create.summary.title')} icon={<FileText size={16} aria-hidden="true" />} className="request-summary">
      <dl className="request-summary__list">
        {rows.map(([label, value]) => (
          <div key={label} className="request-summary__row">
            <dt>{label}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
    </Panel>
  )
}
