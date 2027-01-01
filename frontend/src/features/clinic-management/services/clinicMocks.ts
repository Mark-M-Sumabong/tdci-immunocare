import type { ClinicAttention, ClinicDetail, ClinicFilters, ClinicOptions, ClinicPreset, ClinicRow, ClinicTilesData } from '../types.ts'
import type { ClinicServices } from './index.ts'

// Made-up clinics for the tests.

const PEME = { id: 1, name: 'PEME' }
const DENTAL = { id: 2, name: 'Dental' }
const DOH = { code: 'DOH', name: 'DOH accredited', number: 'D-1', expiresOn: '2027-02-10', status: 'expiring' }

export const sampleClinics: readonly ClinicRow[] = [
  {
    id: 5,
    name: 'Harbor Sample Clinic',
    city: 'Cebu',
    status: 'active',
    services: [PEME, DENTAL],
    accreditations: [DOH],
    nextOpenDay: '2027-01-04',
    booked: 3,
    bookedPercent: 1.3,
    contractUntil: '2027-02-15',
    attention: ['appointments-affected', 'accreditation-expiring', 'contract-expiring'],
  },
  {
    id: 6,
    name: 'North Sample Clinic',
    city: 'Manila',
    status: 'not-accredited',
    services: [PEME],
    accreditations: [],
    nextOpenDay: null,
    booked: 0,
    bookedPercent: null,
    contractUntil: null,
    attention: ['no-contract'],
  },
  {
    id: 7,
    name: 'Old Sample Clinic',
    city: 'Manila',
    status: 'inactive',
    services: [],
    accreditations: [],
    nextOpenDay: null,
    booked: 0,
    bookedPercent: null,
    contractUntil: null,
    attention: [],
  },
]

export const sampleTiles: ClinicTilesData = { total: 3, active: 1, booked: 3, bookedClinics: 1, bookedPercent: 1.3, needsAttention: 2, contractsExpiring: 1 }

export const sampleOptions: ClinicOptions = {
  cities: ['Cebu', 'Manila'],
  services: [PEME, DENTAL],
  accreditations: [{ code: 'DOH', name: 'DOH accredited' }],
  attention: ['appointments-affected', 'no-contract'],
  addableServices: [PEME, DENTAL, { id: 9, name: 'Vaccination' }],
}

/** On a Friday. */
export const sampleDetail: ClinicDetail = {
  clinic: sampleClinics[0],
  version: 7,
  address: '1 Pier Road',
  phone: '+63 32 000 0001',
  email: 'desk@harbor.test',
  timeZoneId: 'Asia/Manila',
  today: '2027-01-01',
  slotLengthMinutes: 30,
  capacityPerSlot: 4,
  hours: [
    { day: 'monday', opensAt: '08:00', closesAt: '17:00' },
    { day: 'friday', opensAt: '08:00', closesAt: '12:00' },
    { day: 'friday', opensAt: '13:00', closesAt: '17:00' },
  ],
  closures: ['02', '03', '04', '05', '06', '07', '08'].map((day, id) => ({ id, date: `2027-01-${day}`, reason: id === 0 ? 'Stocktaking' : null })),
  contacts: [
    { id: 1, name: 'Ana Sample', title: 'Coordinator', email: 'ana@harbor.test', phone: null, isActive: true },
    { id: 2, name: 'Gone Sample', title: null, email: null, phone: null, isActive: false },
  ],
  upcomingAppointments: 3,
  affectedAppointments: 2,
  statusChanges: [],
}

const PRESETS: Record<ClinicPreset, (clinic: ClinicRow) => boolean> = {
  active: (clinic) => clinic.status === 'active',
  booked: (clinic) => clinic.booked > 0,
  'needs-attention': (clinic) => clinic.attention.length > 0,
  'contract-expiring': (clinic) => clinic.attention.includes('contract-expiring' satisfies ClinicAttention),
}

function matches(clinic: ClinicRow, filters: ClinicFilters): boolean {
  return (
    (!filters.q || clinic.name.toLowerCase().includes(filters.q.toLowerCase())) &&
    (!filters.city || clinic.city === filters.city) &&
    (!filters.status || clinic.status === filters.status) &&
    (!filters.preset || PRESETS[filters.preset](clinic))
  )
}

export function mockClinicServices(): ClinicServices {
  return {
    list: async ({ page, pageSize, ...filters }) => {
      const rows = sampleClinics.filter((clinic) => matches(clinic, filters))
      return { items: rows.slice((page - 1) * pageSize, page * pageSize), total: rows.length, page, pageSize }
    },
    summary: async () => sampleTiles,
    filterOptions: async () => sampleOptions,
    clinic: async () => sampleDetail,
    exportList: async () => ({ blob: new Blob(['Clinic']), fileName: 'clinics-2027-01-01.csv' }),
    create: async () => ({ clinicId: 8, id: null, version: 1 }),
  }
}
