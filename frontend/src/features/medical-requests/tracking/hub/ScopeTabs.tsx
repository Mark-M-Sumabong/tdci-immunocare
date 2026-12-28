import { RoutedTabs } from '../../../../components/navigation/RoutedTabs.tsx'
import { appPaths, navigate } from '../../../../routes/appRoute.ts'
import { switchTab, writeHubQuery, type HubQuery, type HubTab } from './hubQuery.ts'
import { ht } from './hubText.ts'

const TRACK = 'track'

/** Whose requests: each tab is its own address. Track Request is a page of its own; the others keep this one. */
export function ScopeTabs({ query, tabs, inTeam, onTab }: { query: HubQuery; tabs: readonly HubTab[]; inTeam: boolean; onTab: (tab: HubTab) => void }) {
  const address = (tab: HubTab) => {
    const search = writeHubQuery(switchTab(query, tab), tabs, inTeam)
    return `${appPaths.teamRequests}${search ? `?${search}` : ''}`
  }
  return (
    <RoutedTabs
      className="hub__tabs"
      label={ht('tabsLabel')}
      activeId={query.tab}
      tabs={[
        { id: TRACK, label: ht(`tabs.${TRACK}`), href: appPaths.track },
        ...tabs.map((tab) => ({ id: tab, label: ht(`tabs.${tab}`), href: address(tab) })),
      ]}
      onNavigate={(href) => {
        const tab = tabs.find((known) => address(known) === href)
        if (tab) {
          onTab(tab)
        } else {
          navigate(href)
        }
      }}
    />
  )
}
