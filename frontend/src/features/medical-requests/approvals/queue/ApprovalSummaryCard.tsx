import { ClipboardCheck } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { StatusChecklist } from '../../../../components/StatusChecklist.tsx'
import type { ApprovalCheck } from '../types.ts'
import { checklistItems, qt } from './queueText.ts'

/** The rule-based checklist (decision 3). A check the viewer may not see isn't in it. */
export function ApprovalSummaryCard({ checks }: { checks: readonly ApprovalCheck[] }) {
  const state = (key: string) => qt(`summary.states.${key}`)
  return (
    <Panel title={qt('summary.title')} icon={<ClipboardCheck size={18} aria-hidden="true" />}>
      <StatusChecklist
        label={qt('summary.title')}
        statusText={{ passed: state('passed'), warning: state('warning'), failed: state('failed'), pending: state('pending') }}
        items={checklistItems(checks)}
      />
    </Panel>
  )
}
