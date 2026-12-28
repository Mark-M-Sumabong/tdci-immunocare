import { RoutedTabs } from '../../../components/navigation/RoutedTabs.tsx'
import { t } from '../../../i18n/i18n.ts'
import { APPROVAL_VIEWS, navigate, type ApprovalView } from '../../../routes/appRoute.ts'
import { listAddress } from '../../../routes/listReturn.ts'

/** Approvals' two views (medical-request-actions.md, P1), for a user who has both; each opens as it was left. `queue`: the first one is the Approvals queue. */
export function ApprovalsViews({ active, queue = false }: { active: ApprovalView; queue?: boolean }) {
  return (
    <RoutedTabs
      label={t('medicalRequests.approvals.views.label')}
      activeId={active}
      tabs={APPROVAL_VIEWS.map((id) => ({ id, label: t(`medicalRequests.approvals.views.${id === 'approvals' && queue ? 'queue' : id}`), href: listAddress(id) }))}
      onNavigate={(href) => navigate(href)}
    />
  )
}
