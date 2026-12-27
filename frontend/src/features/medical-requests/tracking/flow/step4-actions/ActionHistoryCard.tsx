import type { RequestTracking } from '../../types.ts'
import { ft } from '../flowText.ts'
import { ActivityLogCard } from '../step2-tracking/ActivityLogCard.tsx'

/** Action History: step 2's log, with View all to the Audit Trail for those who have it. */
export function ActionHistoryCard(props: Pick<RequestTracking, 'activity' | 'frame'>) {
  return <ActivityLogCard {...props} title={ft('actions.history')} viewAll={ft('actions.viewAll')} />
}
