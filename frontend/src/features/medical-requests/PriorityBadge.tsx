import { StatusBadge } from '../../components/feedback/StatusBadge.tsx'
import { priorityLabel } from './detail/detailText.ts'
import { priorityTone } from './statusConfig.ts'
import type { MedicalRequestPriority } from './types/medicalRequest.ts'

type PriorityBadgeProps = {
  priority: MedicalRequestPriority
  /** Read before the label by screen readers, e.g. "Priority:" when no column header names the badge. */
  prefix?: string
  className?: string
}

/** A request's priority as a badge (medical-request-approvals.md, A4): Critical red, Urgent amber, Standard grey. */
export function PriorityBadge({ priority, prefix, className }: PriorityBadgeProps) {
  return <StatusBadge label={priorityLabel(priority)} tone={priorityTone(priority)} prefix={prefix} className={className} />
}
