import { FilterTabs } from '../../../../components/navigation/FilterTabs.tsx'
import { isClarificationTab, PAGE_TABS, type PageTab } from './clarificationsQuery.ts'
import { clarificationCount, clt } from './clarificationText.ts'

type ClarificationTabsProps = {
  active: PageTab
  counts: Record<PageTab, number | undefined>
  /** The queue's own lists are only for whoever has the queue. */
  queue: boolean
  onTab: (tab: PageTab) => void
}

/** The lists of requests by status, each with its count under the filters set now. The queue's own open in the queue. */
export function ClarificationTabs({ active, counts, queue, onTab }: ClarificationTabsProps) {
  return (
    <FilterTabs
      className="hub__tabs"
      label={clt('tabsLabel')}
      activeId={active}
      tabs={PAGE_TABS.filter((id) => queue || isClarificationTab(id)).map((id) => ({ id, label: clt(`tabs.${id}`), count: counts[id] }))}
      onChange={onTab}
      countText={(count) => clarificationCount('count', count)}
    />
  )
}
