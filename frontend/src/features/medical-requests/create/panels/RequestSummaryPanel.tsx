import { FileText } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { t } from '../../../../i18n/i18n.ts'
import { useMedicalRequestForm } from '../wizard/MedicalRequestFormContext.ts'
import { wizardSteps, type SummaryRow } from '../wizard/wizardConfig.ts'

/**
 * The Request Summary on the right: the request number and status, then each step's rows (its `summaryRows` in
 * wizardConfig.ts, in step order) as the choices are made.
 */
export function RequestSummaryPanel() {
  const form = useMedicalRequestForm()
  const { draft } = form

  const rows: SummaryRow[] = [
    { label: t('medicalRequests.create.summary.requestNumber'), value: draft?.requestNumber ?? t('medicalRequests.create.summary.notSaved') },
    {
      label: t('medicalRequests.create.summary.status'),
      value: draft ? t('medicalRequests.create.summary.statusDraft') : t('medicalRequests.create.summary.statusNew'),
    },
    ...wizardSteps.flatMap((step) => step.summaryRows?.(form) ?? []),
  ]

  return (
    <Panel title={t('medicalRequests.create.summary.title')} icon={<FileText size={16} aria-hidden="true" />} className="request-summary">
      <dl className="request-summary__list">
        {rows.map(({ label, value }) => (
          <div key={label} className="request-summary__row">
            <dt>{label}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
    </Panel>
  )
}
