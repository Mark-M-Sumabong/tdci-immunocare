import { FileText } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { t } from '../../../../i18n/i18n.ts'
import { formatDate, formatDeployment } from '../format.ts'
import { parseShare } from '../wizard/formModel.ts'
import { useMedicalRequestForm } from '../wizard/MedicalRequestFormContext.ts'

/** The Request Summary on the right: the request number once saved, and the Step 1 and 2 choices as they are made. */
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
    [t('medicalRequests.create.summary.services'), serviceNames.length > 0 ? serviceNames.join(', ') : empty],
    [t('medicalRequests.create.summary.package'), values.package?.name ?? empty],
    [t('medicalRequests.create.summary.coverage'), coverage],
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
