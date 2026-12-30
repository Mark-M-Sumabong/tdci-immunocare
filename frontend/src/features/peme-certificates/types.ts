import type { ApiSchemas, Narrow } from '../../api/apiTypes.ts'

// The PEME & Certificates API (docs/architecture/peme-certificates.md, section 6). Codes arrive as strings.

export const CERTIFICATE_STATUSES = ['valid', 'expiring', 'expired', 'missing'] as const
export const RENEWALS = ['not-started', 'late', 'in-progress'] as const
/** The tiles, in the order they are shown. Each counts required certificates only. */
export const CERTIFICATE_PRESETS = ['to-renew', 'expired', 'expiring', 'next', 'renewing', 'missing'] as const

export type CertificateStatus = (typeof CERTIFICATE_STATUSES)[number]
export type Renewal = (typeof RENEWALS)[number]
export type CertificatePreset = (typeof CERTIFICATE_PRESETS)[number]

export type CertificateCrew = ApiSchemas['CertificateCrewView']
export type Certificate = Narrow<ApiSchemas['CertificateView'], { status: CertificateStatus; renewal: Renewal | null }>
export type CertificateRow = { crew: CertificateCrew; certificate: Certificate }
export type CertificateList = Omit<ApiSchemas['CertificateListView'], 'items'> & { items: CertificateRow[] }
/** The side panel. */
export type CertificatePanelData = { crew: CertificateCrew; certificates: Certificate[] }
export type CertificateSummary = ApiSchemas['CertificateSummaryView']
export type CertificateMonth = ApiSchemas['CertificateMonthView']
export type CertificateOptions = ApiSchemas['PemeCertificateOptionsView']

/** What a PEME can wait for (section 3.2). `under-review` stands for the two before it without access to outcomes. */
export const PEME_WAITS = ['answer', 'approval', 'missed', 'confirmation', 'appointment', 'examination', 'results', 'evaluation', 'release', 'under-review'] as const
export type PemeWait = (typeof PEME_WAITS)[number]
export type PemeOutcome = 'cleared' | 'conditionally-cleared' | 'not-cleared' | 'pending'
/** `outcome` and `validUntil` are left out of the answer without access to outcomes, and null on open ones. */
export type Peme = Omit<Narrow<ApiSchemas['PemeView'], { waitingFor: PemeWait | null }>, 'outcome' | 'validUntil'> & {
  outcome?: PemeOutcome | null
  validUntil?: string | null
}
export type PemeCounts = ApiSchemas['PemeCountsView']
export type PemeList = Omit<ApiSchemas['PemeListView'], 'items'> & { items: Peme[] }

export type CertificateRules = ApiSchemas['CertificateRulesView']
export type CertificateRequirement = ApiSchemas['CertificateRequirementView']
export type RequirementCondition = ApiSchemas['RequirementConditionView']
export type ValidityMonths = ApiSchemas['ValidityMonthsView']

/** What narrows the PEME list and its export. */
export type PemeFilters = {
  q?: string
  /** One or more steps, with commas. */
  waiting?: string
  clinic?: number
  appointmentFrom?: string
  appointmentTo?: string
  late?: 'true'
  completed?: 'true'
}

/** What narrows the certificate list and the export. */
export type CertificateFilters = {
  q?: string
  type?: string
  status?: CertificateStatus
  renewal?: Renewal
  required?: 'true'
  expiresFrom?: string
  expiresTo?: string
  vessel?: number
  position?: string
  preset?: CertificatePreset
}
