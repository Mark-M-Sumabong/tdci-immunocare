import { History } from 'lucide-react'
import { DataTable } from '../../../../../components/data/DataTable.tsx'
import { Panel } from '../../../../../components/Panel.tsx'
import { appPaths } from '../../../../../routes/appRoute.ts'
import { formatMoment } from '../../../create/format.ts'
import { followLink } from '../../../list/followLink.ts'
import type { RequestTracking } from '../../types.ts'
import { activityRows, ft } from '../flowText.ts'

type ActivityLogCardProps = Pick<RequestTracking, 'activity' | 'frame'> & {
  /** Defaults to step 2's title. */
  title?: string
  /** The link's text; it then always shows, not only when there is more. */
  viewAll?: string
}

/** The latest activity this viewer may read. The Audit Trail tab, for those who have it, holds the rest. */
export function ActivityLogCard({ activity, frame, title = ft('view.activity'), viewAll }: ActivityLogCardProps) {
  const href = frame.visibleTabs.includes('audit-trail') ? appPaths.requestTab(frame.id, 'audit-trail', 'team') : null
  return (
    <Panel title={title} icon={<History size={18} aria-hidden="true" />}>
      <div className="track__stack">
        <DataTable
          className="track__log"
          rows={activityRows(activity)}
          rowKey={(row) => row.id}
          caption={title}
          empty={ft('view.noActivity')}
          columns={[
            { id: 'at', header: ft('view.activityColumns.at'), cell: (row) => (row.at ? <time dateTime={row.at}>{formatMoment(row.at)}</time> : '—') },
            { id: 'action', header: ft('view.activityColumns.action'), primary: true, cell: (row) => row.action },
            { id: 'by', header: ft('view.activityColumns.by'), cell: (row) => row.by },
            { id: 'remarks', header: ft('view.activityColumns.remarks'), cell: (row) => row.remarks || '—' },
          ]}
        />
        {activity.hasMore || (viewAll && href) ? (
          <p className="hub__muted hub__note">
            {activity.hasMore ? `${ft('view.moreActivity')} ` : null}
            {href ? (
              <a href={href} onClick={(event) => followLink(event, href)}>
                {viewAll ?? ft('view.auditTrail')}
              </a>
            ) : null}
          </p>
        ) : null}
      </div>
    </Panel>
  )
}
