import { CheckCircle2 } from 'lucide-react'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { KeyValueList } from '../../../../components/layout/KeyValueCard.tsx'
import { formatDate } from '../../../../utils/format.ts'
import { formatMoment } from '../../../medical-requests/create/format.ts'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import type { RecordCreated, RecordDraft, RecordValidation } from '../../create/types.ts'
import { ct } from '../../create/wizardText.ts'
import { codeText, COMPLIANCE_TONES } from '../../hub/recordsText.ts'
import type { ComplianceResult } from '../../types.ts'
import { ut } from './uploadForm.ts'

/** What was added. `draft` is the one it was made from. */
export function CompleteStep({ created, draft, validation }: { created: RecordCreated; draft: RecordDraft; validation: RecordValidation | null }) {
  const certificate = draft.certificates[0]
  const compliance = validation?.compliance
  return (
    <StepSection title={ut('steps.complete')}>
      <p className="upload-certificate__status">
        <CheckCircle2 size={20} aria-hidden="true" />
        {ut('completeHint')}
      </p>
      <KeyValueList
        rows={[
          { id: 'record', label: ut('number'), value: created.recordNumber },
          { id: 'crew', label: ct('created.crew'), value: `${draft.crew.name} (${draft.crew.employeeNumber})` },
          { id: 'certificate', label: ut('certificate'), value: [certificate?.typeName, certificate?.number].filter(Boolean).join(' · ') },
          { id: 'expires', label: ct('certificates.expiresOn'), value: certificate?.expiresOn ? formatDate(certificate.expiresOn) : ct('certificates.noExpiry') },
          {
            id: 'compliance',
            label: ct('review.compliance'),
            value: compliance ? <StatusBadge label={codeText('compliance', compliance)} tone={COMPLIANCE_TONES[compliance as ComplianceResult] ?? 'neutral'} /> : null,
          },
          { id: 'on', label: ct('created.on'), value: formatMoment(created.createdAt) },
        ]}
      />
    </StepSection>
  )
}
