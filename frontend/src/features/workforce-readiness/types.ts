import type { ApiSchemas, Narrow } from '../../api/apiTypes.ts'

// The Workforce Readiness API (docs/architecture/workforce-readiness.md, section 6). Codes arrive as strings.

/** Readiness today. */
export const READINESS = ['ready-for-onboarding', 'ready-with-restrictions', 'expired', 'not-ready'] as const
/** Readiness on the joining date. */
export const JOINING_READINESS = ['ready-to-join', 'ready-with-restrictions', 'expires-before-joining', 'not-ready', 'overdue'] as const
/** What is in the way, in the order it is shown (section 3.3). */
export const BLOCKERS = ['not-cleared', 'no-record', 'certificate-expired', 'certificate-missing', 'expires-before-joining'] as const
export const CERTIFICATE_STATUSES = ['valid', 'expiring', 'expired', 'missing'] as const
export const PROGRESS = ['none', 'late', 'in-time'] as const
/** The tiles that filter the list. */
export const WORKFORCE_PRESETS = ['ready-now', 'joining-soon', 'ready-to-join', 'needs-attention', 'expiring-soon'] as const

export type Readiness = (typeof READINESS)[number]
export type JoiningReadiness = (typeof JOINING_READINESS)[number]
export type BlockerCode = (typeof BLOCKERS)[number]
export type CertificateStatus = (typeof CERTIFICATE_STATUSES)[number]
export type Progress = (typeof PROGRESS)[number]
export type WorkforcePreset = (typeof WORKFORCE_PRESETS)[number]

export type WorkforceBlocker = Narrow<ApiSchemas['WorkforceBlockerView'], { code: BlockerCode; actor: 'medical' | 'crewing' }>
export type WorkforceJoining = Narrow<ApiSchemas['WorkforceJoiningView'], { readiness: JoiningReadiness }>
export type WorkforceRequest = ApiSchemas['WorkforceRequestView']
export type WorkforceRow = Narrow<
  ApiSchemas['WorkforceRowView'],
  { readiness: Readiness; progress: Progress; joining: WorkforceJoining | null; mainBlocker: WorkforceBlocker | null }
>
export type WorkforceList = Omit<ApiSchemas['WorkforceListView'], 'items'> & { items: WorkforceRow[] }
export type WorkforceFilterOptions = ApiSchemas['WorkforceFilterOptionsView']
export type WorkforceSummary = ApiSchemas['WorkforceSummaryView']
export type WorkforceWeek = ApiSchemas['WorkforceWeekView']
export type WorkforceVessel = ApiSchemas['WorkforceVesselView']

/** The side panel. */
export type WorkforceCertificate = Narrow<ApiSchemas['WorkforceCertificateView'], { status: CertificateStatus }>
export type WorkforceCrew = Omit<ApiSchemas['WorkforceCrewView'], 'crew' | 'blockers' | 'certificates'> & {
  crew: WorkforceRow
  blockers: WorkforceBlocker[]
  certificates: WorkforceCertificate[]
}

/** What narrows the list and the export. */
export type WorkforceFilters = {
  q?: string
  vessel?: number
  joiningVessel?: number
  position?: string
  readiness?: Readiness
  onJoining?: JoiningReadiness
  blocker?: BlockerCode
  progress?: Progress
  joiningFrom?: string
  joiningTo?: string
  preset?: WorkforcePreset
}
