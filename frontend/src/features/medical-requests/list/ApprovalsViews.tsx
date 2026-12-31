import { hasPermission, Permission } from '../../../auth/permissions.ts'
import { useSession } from '../../../auth/sessionContext.ts'
import { RoutedTabs } from '../../../components/navigation/RoutedTabs.tsx'
import { t } from '../../../i18n/i18n.ts'
import { APPROVAL_VIEWS, appPaths, navigate, type ApprovalView } from '../../../routes/appRoute.ts'
import { listAddress } from '../../../routes/listReturn.ts'

/**
 * Approvals' views (medical-request-actions.md, P1 and Part 3): the new requests, for whoever approves them or has the
 * queue; the changes, for everyone; the clarifications, for whoever reads communication; the crew record
 * updates, for whoever may see clinical details. Each opens as it was left. Nothing shows for a user with only one.
 */
export function ApprovalsViews({ active }: { active: ApprovalView }) {
  const { permissions } = useSession().user
  const queue = hasPermission(permissions, Permission.MedicalRequestsViewApprovalsQueue)
  const offered: Record<ApprovalView, boolean> = {
    approvals: queue || hasPermission(permissions, Permission.MedicalRequestsApprove),
    changes: true,
    clarifications: hasPermission(permissions, Permission.MedicalRequestsViewCommunication),
    'crew-records': hasPermission(permissions, Permission.CrewRecordsView) && hasPermission(permissions, Permission.CrewRecordsViewClinical),
  }
  const views = APPROVAL_VIEWS.filter((id) => offered[id])
  if (views.length < 2) {
    return null
  }
  return (
    <RoutedTabs
      label={t('medicalRequests.approvals.views.label')}
      activeId={active}
      tabs={views.map((id) => ({ id, label: t(`medicalRequests.approvals.views.${id === 'approvals' && queue ? 'queue' : id}`), href: id === 'crew-records' ? appPaths.crewRecordApprovals : listAddress(id) }))}
      onNavigate={(href) => navigate(href)}
    />
  )
}
