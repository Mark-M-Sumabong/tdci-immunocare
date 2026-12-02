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

export type NavChild = {
  key: string
  label: string
}

export type NavItem = {
  key: string
  label: string
  icon: LucideIcon
  children?: NavChild[]
}

/** Sidebar structure: Menu (level 1) items with optional sub-pages. */
export const navigation: NavItem[] = [
  { key: 'dashboard', label: 'Dashboard', icon: LayoutDashboard },
  {
    key: 'medical-requests',
    label: 'Medical Requests',
    icon: ClipboardList,
    children: [
      { key: 'medical-requests/create', label: 'Create Request' },
      { key: 'medical-requests/mine', label: 'My Requests' },
      { key: 'medical-requests/team', label: 'Team Requests' },
      { key: 'medical-requests/approvals', label: 'Approvals' },
    ],
  },
  { key: 'crew-records', label: 'Crew Medical Records', icon: FolderHeart },
  { key: 'clinics', label: 'Clinic Management', icon: Hospital },
  { key: 'peme', label: 'PEME & Certificates', icon: BadgeCheck },
  { key: 'workforce', label: 'Workforce Readiness', icon: UsersRound },
  { key: 'reports', label: 'Reports & Analytics', icon: ChartColumn },
  { key: 'settings', label: 'Settings & Administration', icon: Settings },
]

/** Finds the display label for a navigation key (top-level or child). */
export function findNavLabel(key: string): string {
  for (const item of navigation) {
    if (item.key === key) return item.label
    const child = item.children?.find((c) => c.key === key)
    if (child) return child.label
  }
  return 'Page'
}
