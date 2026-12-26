import { TriangleAlert } from 'lucide-react'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { InitialsAvatar } from '../../../../components/layout/EntitySummaryStrip.tsx'
import { statusTone } from '../../statusConfig.ts'
import type { TrackingItem } from '../types.ts'
import { crewInitials } from './hubQuery.ts'
import { ht, hubStatusLabel, issueLabel } from './hubText.ts'

// Cells the table, the groups and the preview share.

/** Initials, name and crew ID. TODO(photo): initials until a crew photo store exists. */
export function CrewCell({ name, code }: { name: string; code: string | null }) {
  return (
    <span className="hub__crew">
      <InitialsAvatar initials={crewInitials(name)} size={32} />
      <span className="hub__stack">
        <span className="hub__strong">{name}</span>
        {code ? <span className="hub__muted">{code}</span> : null}
      </span>
    </span>
  )
}

/** The status, and what needs attention: codes everyone who can open the request may see, never a document's name. */
export function StatusCell({ request }: { request: Pick<TrackingItem, 'status' | 'issues'> }) {
  return (
    <span className="hub__stack">
      <StatusBadge label={hubStatusLabel(request.status)} tone={statusTone(request.status)} />
      {request.issues.length > 0 ? (
        <span className="hub__issues">
          <TriangleAlert size={13} aria-hidden="true" />
          <span className="visually-hidden">{ht('table.issuesLabel')} </span>
          {request.issues.map(issueLabel).join(', ')}
        </span>
      ) : null}
    </span>
  )
}
