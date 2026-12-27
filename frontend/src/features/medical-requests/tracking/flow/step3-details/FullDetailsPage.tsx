import { useEffect } from 'react'
import { Permission, hasPermission } from '../../../../../auth/permissions.ts'
import { useSession } from '../../../../../auth/sessionContext.ts'
import { ErrorBoundary } from '../../../../../components/feedback/ErrorBoundary.tsx'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { RoutedTabs } from '../../../../../components/navigation/RoutedTabs.tsx'
import { appPaths, navigate } from '../../../../../routes/appRoute.ts'
import { formatMoment } from '../../../create/format.ts'
import { dt } from '../../../detail/detailText.ts'
import { NotesCommunicationTab } from '../../../detail/tabs/communication/NotesCommunicationTab.tsx'
import { apiCommunicationServices } from '../../../detail/tabs/communication/services/index.ts'
import { usePrintTime } from '../../../detail/usePrintTime.ts'
import type { RequestDetail } from '../../../types/requestDetail.ts'
import { useKept } from '../../hub/useKept.ts'
import type { TrackingTabService } from '../../services/trackingTabs.ts'
import type { TrackingTab } from '../../types.ts'
import { ft } from '../flowText.ts'
import { FullDetailsFooter } from './FullDetailsFooter.tsx'
import { TabSectionsRenderer } from './TabSectionsRenderer.tsx'
import { tabOf, trackingTabs } from './trackingTabs.ts'

type FullDetailsPageProps = {
  detail: RequestDetail
  /** The tab in the address, as written. */
  part: string | null
  service: TrackingTabService
  /** Changes when the request is loaded again: the tab loads again too. */
  round: number
  onChanged: () => void
}

/** Step 3, Full Details (medical-request-tracking.md, Module D2). Each tab is an address and loads when it is opened. */
export function FullDetailsPage({ detail, part, service, round, onChanged }: FullDetailsPageProps) {
  const { user } = useSession()
  const printedAt = usePrintTime()
  const tabs = trackingTabs(detail)
  const tab = tabOf(part, tabs)
  const { id } = detail

  // A tab this viewer doesn't have, or that doesn't exist: the address follows what is shown.
  const wrong = part !== null && part !== tab
  useEffect(() => {
    if (wrong) {
      navigate(appPaths.trackRequest(id, 'details'), { replace: true })
    }
  }, [wrong, id])

  return (
    <>
      <RoutedTabs
        label={ft('details.tabsLabel')}
        activeId={tab}
        tabs={tabs.map((tabId) => ({ id: tabId, label: ft(`details.tabs.${tabId}`), href: appPaths.trackRequest(id, 'details', tabId) }))}
        onNavigate={(href) => navigate(href)}
      />
      <p className="print-only request-detail__printed">{dt('printed', { time: formatMoment(printedAt) })}</p>
      <h2 className="print-only request-detail__print-heading">{ft(`details.tabs.${tab}`)}</h2>
      <ErrorBoundary scope="section" resetKey={tab}>
        {tab === 'notes-communication' ? (
          <NotesCommunicationTab
            requestId={id}
            services={apiCommunicationServices}
            permissions={{
              canPost: hasPermission(user.permissions, Permission.MedicalRequestsPostMessage),
              canRecord: hasPermission(user.permissions, Permission.MedicalRequestsRecordExternalMessage),
              canManageNotes: hasPermission(user.permissions, Permission.MedicalRequestsManageNoteItems),
              canSendExternal: hasPermission(user.permissions, Permission.MedicalRequestsSendExternalUpdate),
              canViewClinical: hasPermission(user.permissions, Permission.MedicalRequestsViewClinicalDocuments),
            }}
            closed={detail.closed === true}
            crewName={detail.crew.displayName}
            me={{ userId: user.userId, name: user.displayName }}
          />
        ) : (
          <SectionsTab detail={detail} tab={tab} service={service} round={round} onChanged={onChanged} />
        )}
      </ErrorBoundary>
      <FullDetailsFooter id={id} tab={tab} />
    </>
  )
}

type SectionsTabProps = Omit<FullDetailsPageProps, 'part'> & { tab: Exclude<TrackingTab, 'notes-communication'> }

function SectionsTab({ detail, tab, service, round, onChanged }: SectionsTabProps) {
  const { value, busy, error, retry } = useKept(`${detail.id}-${tab}-${round}`, (signal) => service.get(detail.id, tab, signal))
  // The last answer stays only while the same tab loads again, never under another tab's name.
  const content = value?.tab === tab ? value : null
  if (error) {
    return (
      <InfoCallout tone="danger">
        <p>{ft('details.loadFailed', { message: error })}</p>
        <button type="button" className="button button--small" onClick={retry}>
          {ft('view.retry')}
        </button>
      </InfoCallout>
    )
  }
  return content ? (
    <div className={busy ? 'track__busy' : undefined} aria-busy={busy || undefined}>
      <TabSectionsRenderer content={content} detail={detail} onChanged={onChanged} />
    </div>
  ) : (
    <p role="status">{ft('details.loading')}</p>
  )
}
