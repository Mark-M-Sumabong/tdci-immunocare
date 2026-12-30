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

/** What narrows the list and the export. */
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
