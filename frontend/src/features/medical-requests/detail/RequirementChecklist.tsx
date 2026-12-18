import type { ReactNode } from 'react'
import { StatusChecklist, type StatusChecklistItem } from '../../../components/StatusChecklist.tsx'
import type { DocumentRequirement } from '../types/requestDetail.ts'
import { docText, requirementDetail, requirementStatus } from './documentReviewText.ts'

type RequirementChecklistProps = {
  requirements: readonly DocumentRequirement[]
  /** The row's buttons (Upload, Set Applicability), from its `allowedActions`; nothing when it has none. */
  renderActions?: (requirement: DocumentRequirement) => ReactNode
  /** The id of the visible heading that names the list. */
  labelledBy?: string
  /** Names the list when no visible heading does. */
  label?: string
}

/**
 * The Required Documents Checklist (section 14.1): one line per requirement in the request's snapshot, in its order.
 * Never a file name, so a clinical type's line says only whether it is met (D7).
 */
export function RequirementChecklist({ requirements, renderActions, labelledBy, label }: RequirementChecklistProps) {
  const items: StatusChecklistItem[] = requirements.map((requirement) => ({
    id: String(requirement.id),
    label: requirement.documentType,
    status: requirementStatus(requirement),
    detail: requirementDetail(requirement),
    action: renderActions && requirement.allowedActions.length > 0 ? renderActions(requirement) : undefined,
  }))
  return (
    <StatusChecklist
      items={items}
      statusText={{ passed: docText('checklist.met'), failed: docText('checklist.missing') }}
      labelledBy={labelledBy}
      label={label}
      className="requirement-checklist"
    />
  )
}
