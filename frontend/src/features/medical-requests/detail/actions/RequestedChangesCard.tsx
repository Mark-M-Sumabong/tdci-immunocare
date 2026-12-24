import { GitCompareArrows } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { KeyValueList } from '../../../../components/layout/KeyValueCard.tsx'
import { ChangesTable } from './ChangesTable.tsx'
import { at } from './actionText.ts'
import type { ChangeReason, ChangeRequest } from './types.ts'

type RequestedChangesCardProps = {
  changeRequest: ChangeRequest
  /** The kind's reason list, for the reason's name; without it the code shows. */
  reasons: readonly ChangeReason[]
}

/** What was asked for and why, for its author and for whoever decides it. */
export function RequestedChangesCard({ changeRequest, reasons }: RequestedChangesCardProps) {
  const { changes, reasonCode, reasonText } = changeRequest
  const reason = reasonCode ? (reasons.find((candidate) => candidate.code === reasonCode)?.name ?? reasonCode) : null
  return (
    <Panel title={at('changes.title')} icon={<GitCompareArrows size={18} aria-hidden="true" />}>
      <ChangesTable changes={changes} caption={at('changes.caption')} />
      <KeyValueList
        className="changes-table__reason"
        rows={[
          { id: 'reason', label: at('edit.reason.code'), value: reason },
          { id: 'justification', label: at('edit.reason.text'), value: reasonText },
        ]}
      />
    </Panel>
  )
}
