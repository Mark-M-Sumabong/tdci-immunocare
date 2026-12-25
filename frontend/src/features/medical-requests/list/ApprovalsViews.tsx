import { RoutedTabs } from '../../../components/navigation/RoutedTabs.tsx'
import { t } from '../../../i18n/i18n.ts'
import { navigate, REQUEST_ORIGINS, type RequestOrigin } from '../../../routes/appRoute.ts'
import { listAddress } from '../../../routes/listReturn.ts'

/** Approvals' two views (medical-request-actions.md, P1), for a user who has both; each opens as it was left. */
export function ApprovalsViews({ active }: { active: RequestOrigin }) {
  return (
    <RoutedTabs
      label={t('medicalRequests.approvals.views.label')}
      activeId={active}
      tabs={REQUEST_ORIGINS.map((id) => ({ id, label: t(`medicalRequests.approvals.views.${id}`), href: listAddress(id) }))}
      onNavigate={(href) => navigate(href)}
    />
  )
}
