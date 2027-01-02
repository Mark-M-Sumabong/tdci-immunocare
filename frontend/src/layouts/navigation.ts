import {
  BadgeCheck,
  ChartColumn,
  ClipboardList,
  FolderHeart,
  Hospital,
  LayoutDashboard,
  Settings,
  UsersRound,
  type LucideIcon,
} from 'lucide-react'
import { Permission, hasPermission, type PermissionCode } from '../auth/permissions.ts'

export type NavChild = {
  key: string
  label: string
  /** Shown only to users with this permission. */
  permission: PermissionCode
}

export type NavItem = {
  key: string
  label: string
  icon: LucideIcon
  /**
   * Module access: shown only to users with this permission (a parent also needs a visible child). A parent
   * without one is shown whenever any of its sub-pages is.
   */
  permission?: PermissionCode
  children?: NavChild[]
}

/** The PEME tab of PEME & Certificates: not a menu item, but the dashboard has a shortcut to it. */
export const PEME_REQUESTS = 'peme/requests'

/**
 * Sidebar structure: Menu (level 1) items with optional sub-pages, each with the permission it needs.
 */
export const navigation: NavItem[] = [
  { key: 'dashboard', label: 'Dashboard', icon: LayoutDashboard, permission: Permission.DashboardView },
  {
    key: 'medical-requests',
    label: 'Medical Requests',
    icon: ClipboardList,
    permission: Permission.MedicalRequestsView,
    children: [
      { key: 'medical-requests/create', label: 'Create Request', permission: Permission.MedicalRequestsCreate },
      { key: 'medical-requests/mine', label: 'My Requests', permission: Permission.MedicalRequestsView },
      { key: 'medical-requests/team', label: 'Team Requests', permission: Permission.MedicalRequestsView },
      // Changes and escalations reach people without the approve permission (medical-request-actions.md, X-11).
      { key: 'medical-requests/approvals', label: 'Approvals', permission: Permission.MedicalRequestsView },
    ],
  },
  {
    key: 'crew-records',
    label: 'Crew Medical Records',
    icon: FolderHeart,
    // Planning verifies documents, also without access to the records.
    children: [
      { key: 'crew-records/all', label: 'All Records', permission: Permission.CrewRecordsView },
      { key: 'crew-records/history', label: 'Medical History', permission: Permission.CrewRecordsView },
      { key: 'crew-records/certificates', label: 'Certificates & Clearances', permission: Permission.CrewRecordsView },
      { key: 'crew-records/requests', label: 'Record Requests', permission: Permission.CrewRecordsView },
      { key: 'crew-records/verify', label: 'Verify a Document', permission: Permission.CrewRecordsVerifyClearance },
    ],
  },
  { key: 'clinics', label: 'Clinic Management', icon: Hospital, permission: Permission.ClinicsView },
  { key: 'peme', label: 'PEME & Certificates', icon: BadgeCheck, permission: Permission.PemeView },
  { key: 'workforce', label: 'Workforce Readiness', icon: UsersRound, permission: Permission.WorkforceView },
  { key: 'reports', label: 'Reports & Analytics', icon: ChartColumn, permission: Permission.ReportsView },
  {
    key: 'settings',
    label: 'Settings & Administration',
    icon: Settings,
    children: [
      { key: 'settings/users', label: 'Users & Roles', permission: Permission.UsersManage },
      { key: 'settings/audit', label: 'Audit Log', permission: Permission.AuditView },
    ],
  },
]

/** The menu as this user may see it: items and sub-pages they lack the permission for are left out. */
export function visibleNavigation(permissions: readonly string[]): NavItem[] {
  return navigation
    .filter((item) => !item.permission || hasPermission(permissions, item.permission))
    .map((item) =>
      item.children ? { ...item, children: item.children.filter((c) => hasPermission(permissions, c.permission)) } : item,
    )
    .filter((item) => !item.children || item.children.length > 0)
}

/** Whether the user may open the page with this navigation key (a top-level item or a sub-page). */
export function canOpen(permissions: readonly string[], key: string): boolean {
  return visibleNavigation(permissions).some(
    (item) => (item.key === key && !item.children) || item.children?.some((c) => c.key === key),
  )
}

/** The page to start on: the dashboard if allowed, otherwise the first page the user may open; null if none. */
export function startPage(permissions: readonly string[]): string | null {
  const first = visibleNavigation(permissions)[0]
  return first ? (first.children?.[0]?.key ?? first.key) : null
}

/** Finds the display label for a navigation key (top-level or child). */
export function findNavLabel(key: string): string {
  for (const item of navigation) {
    if (item.key === key) return item.label
    const child = item.children?.find((c) => c.key === key)
    if (child) return child.label
  }
  return 'Page'
}
