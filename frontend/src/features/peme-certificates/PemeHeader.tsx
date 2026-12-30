import { BadgeCheck } from 'lucide-react'
import '../../components/navigation/FilterTabs.css'
import { PageHeader } from '../../components/layout/PageHeader.tsx'
import { appPaths, type PemeTab } from '../../routes/appRoute.ts'
import { followLink } from '../medical-requests/list/followLink.ts'
import { pemeTabs } from './certificateRights.ts'
import { pt } from './certificateText.ts'

const PATHS: Record<PemeTab, string> = { certificates: appPaths.peme, requests: appPaths.pemeRequests, rules: appPaths.pemeRules }

/** The title and the tabs this user may open. Each tab has its own address, so they are links. */
export function PemeHeader({ active, permissions }: { active: PemeTab; permissions: readonly string[] }) {
  const tabs = pemeTabs(permissions)
  return (
    <>
      <PageHeader title={pt('title')} icon={<BadgeCheck size={24} aria-hidden="true" />} />
      <p className="hub__subtitle">{pt(`tabs.${active}.subtitle`)}</p>
      {tabs.length > 1 ? (
        <nav className="filter-tabs peme__tabs" aria-label={pt('tabs.label')}>
          {tabs.map((tab) => (
            <a
              key={tab}
              href={PATHS[tab]}
              className={`filter-tabs__tab${tab === active ? ' filter-tabs__tab--active' : ''}`}
              aria-current={tab === active ? 'page' : undefined}
              onClick={(event) => followLink(event, PATHS[tab])}
            >
              {pt(`tabs.${tab}.name`)}
            </a>
          ))}
        </nav>
      ) : null}
    </>
  )
}
