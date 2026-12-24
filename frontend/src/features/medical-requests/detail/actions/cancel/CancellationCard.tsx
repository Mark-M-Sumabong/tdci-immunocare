import { FileX2 } from 'lucide-react'
import { KeyValueCard } from '../../../../../components/layout/KeyValueCard.tsx'
import { formatDate } from '../../../create/format.ts'
import { at } from '../actionText.ts'
import type { ChangeReason, ChangeRequest } from '../types.ts'
import { storedCancellation } from './cancellationForm.ts'

/** What was asked for and why, for its author and for whoever decides it. */
export function CancellationCard({ changeRequest, reasons }: { changeRequest: ChangeRequest; reasons: readonly ChangeReason[] }) {
  const { reasonCode, reasonText } = changeRequest
  const { effectiveDate, chargesAcknowledged } = storedCancellation(changeRequest.payload)
  return (
    <KeyValueCard
      title={at('cancel.details.title')}
      titleIcon={<FileX2 size={18} aria-hidden="true" />}
      rows={[
        { id: 'type', label: at('cancel.details.type'), value: at('cancel.details.entire') },
        { id: 'reason', label: at('cancel.details.reason'), value: reasons.find((reason) => reason.code === reasonCode)?.name ?? reasonCode },
        { id: 'date', label: at('cancel.details.date'), value: effectiveDate ? formatDate(effectiveDate) : null },
        { id: 'justification', label: at('cancel.details.justification'), value: reasonText },
        ...(chargesAcknowledged ? [{ id: 'charges', label: at('cancel.details.charges'), value: at('cancel.details.chargesAcknowledged') }] : []),
      ]}
    />
  )
}
