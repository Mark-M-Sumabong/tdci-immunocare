import { useEffect, useRef, type ReactNode } from 'react'
import { auditText } from './auditText.ts'
import { AccessLogSection } from './sections/AccessLogSection.tsx'
import { AuditTrailTableSection } from './sections/AuditTrailTableSection.tsx'
import { IntegritySection } from './sections/IntegritySection.tsx'
import { VersionHistorySection } from './sections/VersionHistorySection.tsx'
import type { AuditServices } from './services/index.ts'
import { useAuditTrailTab, type AuditPermissions, type AuditTrailTabState } from './useAuditTrail.ts'
import './AuditTrailTab.css'

/** The tab's sections. Each loads on its own, so one failing leaves the others on screen. */
type AuditSectionType = 'auditTrailTable' | 'versionHistory' | 'accessLog' | 'integrity'

/** The layouts: which sections go in the main and the side column (one layout, `default`, so far). */
const AUDIT_LAYOUTS: Record<'default', { main: AuditSectionType[]; side: AuditSectionType[] }> = {
  default: {
    main: ['auditTrailTable'],
    side: ['versionHistory', 'accessLog', 'integrity'],
  },
}

/** A section's component; null when the viewer doesn't get it (the access log without ViewAccessLog). */
function render(type: AuditSectionType, tab: AuditTrailTabState): ReactNode {
  switch (type) {
    case 'auditTrailTable':
      return <AuditTrailTableSection key={type} events={tab.events} />
    case 'versionHistory':
      return <VersionHistorySection key={type} versions={tab.versions} />
    case 'accessLog':
      return tab.accessLog ? (
        <AccessLogSection
          key={type}
          log={tab.accessLog.log}
          page={tab.accessLog.page}
          expanded={tab.accessLog.expanded}
          onPage={tab.accessLog.setPage}
          onExpand={tab.accessLog.setExpanded}
        />
      ) : null
    case 'integrity':
      return <IntegritySection key={type} integrity={tab.integrity} canVerify={tab.canVerify} />
  }
}

/**
 * The Audit Trail tab (medical-request-detail.md, section 18): the request's journal with filters kept in the address,
 * and beside it Version History, the Access Log (ViewAccessLog only) and the integrity of the client's audit trail. The
 * server decides what each viewer sees; this screen only fills in the texts.
 */
type AuditTrailTabProps = {
  id: number
  services: AuditServices
  /** From the session: which optional parts to show. Hiding is convenience; the API checks each read itself. */
  permissions: AuditPermissions
  /** Raised by the page after an action changed the request: the list, versions and access log load again. */
  refreshKey: number
}

export function AuditTrailTab({ id, services, permissions, refreshKey }: AuditTrailTabProps) {
  const tab = useAuditTrailTab(id, services, permissions)
  // The key the tab opened with needs no refresh: opening it just loaded everything (and each load is access-logged).
  const seenKey = useRef(refreshKey)
  useEffect(() => {
    if (refreshKey !== seenKey.current) {
      seenKey.current = refreshKey
      tab.refresh()
    }
    // Only a new key refreshes; `tab` is rebuilt on every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [refreshKey])

  const layout = AUDIT_LAYOUTS.default
  return (
    <div className="request-details audit-tab" role="group" aria-label={auditText('columnsLabel')}>
      <div className="request-details__main">{layout.main.map((type) => render(type, tab))}</div>
      <div className="request-details__side">{layout.side.map((type) => render(type, tab))}</div>
    </div>
  )
}
