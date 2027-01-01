import type { ApiSchemas, Narrow } from '../../api/apiTypes.ts'

// The Clinic Management API (docs/architecture/clinic-management.md, section 6). Codes arrive as strings.

export const CLINIC_STATUSES = ['active', 'not-accredited', 'inactive'] as const
/** Most urgent first. `no-prices` only reaches those who may see costs. */
export const CLINIC_ATTENTION = [
  'appointments-affected',
  'no-services',
  'no-hours',
  'accreditation-expired',
  'contract-expired',
  'no-contract',
  'no-prices',
  'accreditation-expiring',
  'contract-expiring',
] as const
/** The tiles, in the order they are shown. */
export const CLINIC_PRESETS = ['active', 'booked', 'needs-attention', 'contract-expiring'] as const
export const WEEKDAYS = ['monday', 'tuesday', 'wednesday', 'thursday', 'friday', 'saturday', 'sunday'] as const

export type ClinicStatus = (typeof CLINIC_STATUSES)[number]
export type ClinicAttention = (typeof CLINIC_ATTENTION)[number]
export type ClinicPreset = (typeof CLINIC_PRESETS)[number]
export type Weekday = (typeof WEEKDAYS)[number]

export type ClinicRow = Narrow<ApiSchemas['ClinicListItemView'], { status: ClinicStatus; attention: ClinicAttention[] }>
export type ClinicList = Omit<ApiSchemas['ClinicListView'], 'items'> & { items: ClinicRow[] }
export type ClinicTilesData = ApiSchemas['ClinicTilesView']
export type ClinicOptions = Narrow<ApiSchemas['ClinicFilterOptionsView'], { attention: ClinicAttention[] }>
export type ClinicHours = Narrow<ApiSchemas['ClinicHoursView'], { day: Weekday }>
export type ClinicDetail = Omit<ApiSchemas['ClinicDetailView'], 'clinic' | 'hours'> & { clinic: ClinicRow; hours: ClinicHours[] }
export type NewClinic = ApiSchemas['NewClinicInput']
export type ClinicChange = ApiSchemas['ClinicChangeView']

/** What narrows the list and its export. */
export type ClinicFilters = {
  q?: string
  city?: string
  service?: number
  accreditation?: string
  status?: ClinicStatus
  attention?: ClinicAttention
  preset?: ClinicPreset
}
