import { UserRoundCheck } from 'lucide-react'
import { appPaths, navigate } from '../../../../../routes/appRoute.ts'
import { formatMoment } from '../../../create/format.ts'
import { SlaTurnaroundCard } from '../../../detail/overviewCards.tsx'
import { RequestSummary } from '../../../detail/RequestFrameParts.tsx'
import { NextActionCard } from '../../../detail/sharedCards.tsx'
import type { RequestTracking } from '../../types.ts'
import { ft } from '../flowText.ts'
import { ActivityLogCard } from './ActivityLogCard.tsx'
import { DocumentsResultsStatusCard } from './DocumentsResultsStatusCard.tsx'
import { LinkedRequestsCard, RelatedActionShortcuts } from './RelatedActionShortcuts.tsx'
import { CurrentStatusCard, ProgressDonutCard, ProgressTimelineCard } from './statusCards.tsx'

/**
 * Step 2, View Tracking (medical-request-tracking.md, Module C2). Read only: the strip, the SLA and Next Action are the
 * request page's own cards, and every action leads to step 4.
 */
export function ViewTrackingStep({ view, busy }: { view: RequestTracking; busy: boolean }) {
  const { frame, assignee } = view
  return (
    <div className={`track__view${busy ? ' track__busy' : ''}`} aria-busy={busy || undefined}>
      <RequestSummary
        detail={frame}
        progress={false}
        extraItems={[
          {
            id: 'responsible',
            label: ft('view.responsible'),
            value: assignee ? (assignee.name ?? ft('view.someone')) : ft('view.noResponsible'),
            secondary: assignee ? ft('view.assigned', { time: formatMoment(assignee.assignedAt) }) : undefined,
            icon: <UserRoundCheck size={18} />,
          },
        ]}
      />
      <ProgressTimelineCard view={view} />
      <div className="track__cards">
        <SlaTurnaroundCard sla={view.sla} title={ft('view.sla')} />
        <div className="track__stack">
          <CurrentStatusCard view={view} />
          <NextActionCard
            nextAction={view.nextAction}
            actions={frame.allowedActions}
            onAction={(action) => navigate(appPaths.trackRequest(frame.id, 'actions', action))}
          />
        </div>
        <ProgressDonutCard view={view} />
      </div>
      <div className="track__lower">
        <ActivityLogCard activity={view.activity} frame={frame} />
        <DocumentsResultsStatusCard documents={view.documents} />
      </div>
      <LinkedRequestsCard links={view.links} />
      <RelatedActionShortcuts id={frame.id} shortcuts={view.shortcuts} />
    </div>
  )
}
