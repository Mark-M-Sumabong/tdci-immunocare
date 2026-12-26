import { History } from 'lucide-react'
import { DataTable } from '../../../../../components/data/DataTable.tsx'
import { Panel } from '../../../../../components/Panel.tsx'
import { appPaths } from '../../../../../routes/appRoute.ts'
import { formatMoment } from '../../../create/format.ts'
import { followLink } from '../../../list/followLink.ts'
import type { RequestTracking } from '../../types.ts'
import { activityRows, ft } from '../flowText.ts'

/** The latest activity this viewer may read. The Audit Trail tab, for those who have it, holds the rest. */
export function ActivityLogCard({ view }: { view: RequestTracking }) {
  const { activity, frame } = view
  const href = frame.visibleTabs.includes('audit-trail') ? appPaths.requestTab(frame.id, 'audit-trail', 'team') : null
  return (
    <Panel title={ft('view.activity')} icon={<History size={18} aria-hidden="true" />}>
      <div className="track__stack">
        <DataTable
          className="track__log"
          rows={activityRows(activity)}
          rowKey={(row) => row.id}
          caption={ft('view.activity')}
          empty={ft('view.noActivity')}
          columns={[
            { id: 'at', header: ft('view.activityColumns.at'), cell: (row) => (row.at ? <time dateTime={row.at}>{formatMoment(row.at)}</time> : '—') },
            { id: 'action', header: ft('view.activityColumns.action'), primary: true, cell: (row) => row.action },
            { id: 'by', header: ft('view.activityColumns.by'), cell: (row) => row.by },
            { id: 'remarks', header: ft('view.activityColumns.remarks'), cell: (row) => row.remarks || '—' },
          ]}
        />
        {activity.hasMore ? (
          <p className="hub__muted hub__note">
            {ft('view.moreActivity')}{' '}
            {href ? (
              <a href={href} onClick={(event) => followLink(event, href)}>
                {ft('view.auditTrail')}
              </a>
            ) : null}
          </p>
        ) : null}
      </div>
    </Panel>
  )
}
