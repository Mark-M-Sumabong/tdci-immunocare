import { t } from '../../../../../i18n/i18n.ts'
import type { MedicalRequestForm } from '../../wizard/MedicalRequestFormContext.ts'
import type { SummaryRow } from '../../wizard/wizardConfig.ts'

/** Step 4's row in the Request Summary: how many files are included in the request, once Step 4 has loaded them. */
export function reviewAttachSummary({ reviewAttach }: MedicalRequestForm): SummaryRow[] {
  const included = reviewAttach.attachments.filter((a) => a.includeInRequest).length
  const value =
    reviewAttach.attachments.length === 0
      ? t('medicalRequests.create.summary.empty')
      : t('medicalRequests.create.summary.documentsIncluded', { count: included })
  return [{ label: t('medicalRequests.create.summary.documents'), value }]
}
