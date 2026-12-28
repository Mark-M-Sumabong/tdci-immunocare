import { FilterTabs } from '../../../../components/navigation/FilterTabs.tsx'
import { APPROVALS_TABS, type ApprovalsCounts, type ApprovalsTab } from '../types.ts'
import { counted, qt } from './queueText.ts'

/** The approval statuses, each with its count under the filters set now. */
export function ApprovalTabs({ active, counts, onTab }: { active: ApprovalsTab; counts: ApprovalsCounts | null; onTab: (tab: ApprovalsTab) => void }) {
  return (
    <FilterTabs
      className="hub__tabs"
      label={qt('tabsLabel')}
      activeId={active}
      tabs={APPROVALS_TABS.map((id) => ({ id, label: qt(`tabs.${id}`), count: counts?.[id] }))}
      onChange={onTab}
      countText={(count) => counted('count', count)}
    />
  )
}
