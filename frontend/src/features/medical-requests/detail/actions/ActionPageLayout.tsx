import type { ReactNode } from 'react'
import { ArrowLeft, CalendarClock, Pencil, TriangleAlert, XCircle } from 'lucide-react'
import { PageHeader } from '../../../../components/layout/PageHeader.tsx'
import { appPaths, navigate, type RequestActionPageId, type RequestOrigin } from '../../../../routes/appRoute.ts'
import { listAddress } from '../../../../routes/listReturn.ts'
import type { RequestAction, RequestDetail } from '../../types/requestDetail.ts'
import { HeaderActions, HeaderMeta, RequestSummary } from '../RequestFrameParts.tsx'
import { dt } from '../detailText.ts'
import { isActionPage, pageOf } from './actionPages.ts'
import { at } from './actionText.ts'
import { useUnsavedChanges } from './useUnsavedChanges.tsx'
import '../RequestDetailPage.css'
import './actions.css'

const ICONS: Record<RequestActionPageId, typeof Pencil> = {
  edit: Pencil,
  reschedule: CalendarClock,
  escalate: TriangleAlert,
  cancel: XCircle,
}

type ActionPageLayoutProps = {
  requestId: number
  action: RequestActionPageId
  from: RequestOrigin | null
  /** The request's frame; null until it has loaded (then only the header and `children` show). */
  detail: RequestDetail | null
  /** The form has unsaved changes: leaving asks first. */
  dirty?: boolean
  /** The right rail, e.g. the Request Timeline and the Next Action card. */
  rail?: ReactNode
  /** The form's own buttons, opposite Back to Request. */
  footer?: ReactNode
  /** The request is finished here: the footer goes back to the list instead. The breadcrumb still leads to the request. */
  backToList?: boolean
  children: ReactNode
}

/**
 * The frame of an action page (Edit, Reschedule, Escalate, Cancel): the page header with this action's button
 * highlighted, the crew summary, the workflow tracker, the content with its right rail, and Back to Request. There is
 * no tab bar here. The header shows only the actions that have a page; the others stay on the request page.
 */
export function ActionPageLayout({ requestId, action, from, detail, dirty = false, rail, footer, backToList = false, children }: ActionPageLayoutProps) {
  const unsavedDialog = useUnsavedChanges(dirty)
  const requestPath = appPaths.request(requestId, from)
  const title = at(`pages.${action}.title`)
  const Icon = ICONS[action]

  const listPath = listAddress(from === 'approvals' ? 'approvals' : 'my-requests')

  const select = (next: RequestAction) => {
    if (detail && next !== action) {
      // An action with a dialog is opened from the request page.
      const page = pageOf(next, detail.status)
      navigate(page ? appPaths.requestAction(requestId, page, from) : requestPath)
    }
  }

  return (
    <div className="request-detail">
      <PageHeader
        title={title}
        icon={<Icon size={22} />}
        breadcrumbs={[
          from === 'approvals'
            ? { id: 'approvals', label: dt('breadcrumbs.approvals'), href: listPath }
            : { id: 'my-requests', label: dt('breadcrumbs.myRequests'), href: listPath },
          { id: 'request', label: dt('breadcrumbs.current'), href: requestPath },
          { id: 'action', label: title },
        ]}
        breadcrumbLabel={dt('breadcrumbLabel')}
        onNavigate={(href) => navigate(href)}
        meta={detail ? <HeaderMeta detail={detail} /> : null}
        readOnly={detail?.closed ? { label: dt('closed.label'), description: dt('closed.description') } : undefined}
        actions={detail ? <HeaderActions actions={detail.allowedActions.filter(isActionPage)} current={action} onSelect={select} /> : null}
      />
      {detail ? <RequestSummary detail={detail} /> : null}
      <div className={rail ? 'action-page action-page--with-rail' : 'action-page'}>
        <div className="action-page__main">{children}</div>
        {rail ? (
          <aside className="action-page__rail" aria-label={at('rail')}>
            {rail}
          </aside>
        ) : null}
      </div>
      <footer className="request-detail__footer print-hidden">
        <button type="button" className="button" onClick={() => navigate(backToList ? listPath : requestPath)}>
          <ArrowLeft size={16} aria-hidden="true" />
          {backToList ? at(from === 'approvals' ? 'backToApprovals' : 'backToMyRequests') : at('back')}
        </button>
        {footer}
      </footer>
      {unsavedDialog}
    </div>
  )
}
