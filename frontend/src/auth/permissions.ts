/**
 * Permission codes, the same as the backend's Permissions.cs. The API enforces them; the frontend only
 * uses them to show what the user can use (menu, shortcuts, buttons). Hiding is convenience, not security.
 */
export const Permission = {
  DashboardView: 'dashboard.view',
  MedicalRequestsView: 'medical-requests.view',
  MedicalRequestsCreate: 'medical-requests.create',
  /** Step 5: submit a draft (section 14.10). */
  MedicalRequestsSubmit: 'medical-requests.submit',
  MedicalRequestsApprove: 'medical-requests.approve',
  CrewRecordsView: 'crew-records.view',
  CrewRecordsEdit: 'crew-records.edit',
  ClinicsView: 'clinics.view',
  ClinicsManage: 'clinics.manage',
  PemeView: 'peme.view',
  PemeManage: 'peme.manage',
  WorkforceView: 'workforce.view',
  ReportsView: 'reports.view',
  UsersManage: 'users.manage',
  AuditView: 'audit.view',
} as const

export type PermissionCode = (typeof Permission)[keyof typeof Permission]

/** Whether the signed-in user's access token carries the permission. */
export function hasPermission(permissions: readonly string[], permission: PermissionCode): boolean {
  return permissions.includes(permission)
}
