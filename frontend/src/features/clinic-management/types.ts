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
export type ClinicPerson = ApiSchemas['ClinicPersonView']
export type ClinicAccreditation = ApiSchemas['ClinicAccreditationView']

/** Of a day or a slot; a slot is never closed. */
export const DAY_STATUSES = ['available', 'full', 'closed', 'past'] as const
/** Why an appointment doesn't fit the clinic. */
export const APPOINTMENT_PROBLEMS = ['closed', 'not-a-slot', 'service-not-offered'] as const
/** The stages in which a request holds an appointment that is still to come. */
export const APPOINTMENT_STAGES = ['PendingApproval', 'Approved', 'Scheduled'] as const

export type DayStatus = (typeof DAY_STATUSES)[number]
export type ClinicDay = Narrow<ApiSchemas['ClinicDayView'], { status: DayStatus }>
export type ClinicCalendar = Omit<ApiSchemas['ClinicCalendarView'], 'days'> & { days: ClinicDay[] }
export type ClinicAppointment = ApiSchemas['ClinicAppointmentView']
export type ClinicAppointments = ApiSchemas['ClinicAppointmentsView']
export type ClinicImpact = ApiSchemas['ClinicImpactView']
/** When a price or a contract applies. */
export const PERIOD_STATUSES = ['current', 'upcoming', 'past'] as const
/** One called off never began. */
export const CONTRACT_STATUSES = [...PERIOD_STATUSES, 'called-off'] as const
export const PRICE_KINDS = ['bundle', 'inclusion'] as const

export type PeriodStatus = (typeof PERIOD_STATUSES)[number]
export type ContractStatus = (typeof CONTRACT_STATUSES)[number]
export type PriceKind = (typeof PRICE_KINDS)[number]
export type ClinicPriceVersion = Narrow<ApiSchemas['ClinicPriceVersionView'], { status: PeriodStatus }>
export type ClinicPriceItem = Omit<ApiSchemas['ClinicPriceItemView'], 'kind' | 'status' | 'versions'> & { kind: PriceKind; status: PeriodStatus; versions: ClinicPriceVersion[] }
export type PriceablePackage = ApiSchemas['PriceablePackageView']
export type ClinicPrices = Omit<ApiSchemas['ClinicPricesView'], 'items'> & { items: ClinicPriceItem[] }
export type ClinicContract = Narrow<ApiSchemas['ClinicContractView'], { status: ContractStatus }>
export type ClinicContracts = { items: ClinicContract[] }
export type ClinicImpactInput = ApiSchemas['ClinicImpactInput']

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
