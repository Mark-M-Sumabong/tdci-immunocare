import type { ClinicAppointments, ClinicAttention, ClinicCalendar, ClinicChange, ClinicContract, ClinicDetail, ClinicFilters, ClinicImpact, ClinicOptions, ClinicPreset, ClinicPrices, ClinicRow, ClinicTilesData } from '../types.ts'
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

export const sampleCalendar: ClinicCalendar = {
  month: '2027-01',
  offered: true,
  capacityPerSlot: 4,
  days: [
    { date: '2027-01-01', status: 'available', isClosure: false, closureReason: null, booked: 1, capacity: 64, affected: 0, slots: [{ startTime: '08:00', status: 'available', booked: 1 }] },
    { date: '2027-01-02', status: 'closed', isClosure: true, closureReason: 'Stocktaking', booked: 2, capacity: 0, affected: 2, slots: [] },
    { date: '2027-01-03', status: 'closed', isClosure: false, closureReason: null, booked: 0, capacity: 0, affected: 0, slots: [] },
  ],
}

const appointment = { crewId: 9, employeeNumber: 'E-9', name: 'Sample, Crew', timeZoneId: 'Asia/Manila' }

export const sampleAppointments: ClinicAppointments = {
  items: [
    { ...appointment, requestId: 31, requestNumber: 'MR-31', stage: 'Scheduled', date: '2027-01-02', startTime: '08:00', problem: 'closed' },
    { ...appointment, requestId: 32, requestNumber: 'MR-32', stage: 'Approved', date: '2027-01-04', startTime: '09:30', problem: null },
  ],
  total: 12,
  hidden: 3,
  page: 1,
  pageSize: 10,
}

export const sampleImpact: ClinicImpact = { affected: 3, items: sampleAppointments.items.slice(0, 1), hidden: 2, overbookedSlots: 1, openRequests: null }

const XRAY = { id: 21, name: 'Chest X-ray' }
const BLOOD = { id: 22, name: 'Blood test' }
const PACKAGE = { id: 3, name: 'Standard PEME' }

export const samplePrices: ClinicPrices = {
  items: [
    {
      code: 'PEME-STD',
      name: 'PEME bundle',
      kind: 'bundle',
      package: PACKAGE,
      covers: [XRAY, BLOOD],
      status: 'current',
      versions: [
        { id: 43, version: 3, price: '1400.00', currency: 'PHP', from: '2027-02-01', lastDay: null, status: 'upcoming' },
        { id: 42, version: 2, price: '1250.50', currency: 'PHP', from: '2026-06-01', lastDay: '2027-01-31', status: 'current' },
        { id: 41, version: 1, price: '1100.00', currency: 'PHP', from: '2026-01-01', lastDay: '2026-05-31', status: 'past' },
      ],
    },
  ],
  unpricedPackages: [{ id: 4, name: 'Dental check' }],
  packages: [{ ...PACKAGE, inclusions: [XRAY, BLOOD] }],
}

export const sampleContracts: ClinicContract[] = [
  { id: 3, reference: 'C-2028', startsOn: '2027-07-01', endsOn: '2028-06-30', notes: null, endedOn: null, endReason: null, status: 'upcoming' },
  { id: 2, reference: 'C-2027', startsOn: '2026-07-01', endsOn: '2027-06-30', notes: 'Yearly', endedOn: null, endReason: null, status: 'current' },
  { id: 1, reference: 'C-2026', startsOn: '2025-07-01', endsOn: '2026-06-30', notes: null, endedOn: '2026-05-31', endReason: 'Moved', status: 'past' },
  { id: 4, reference: 'C-X', startsOn: '2029-07-01', endsOn: '2030-06-30', notes: null, endedOn: '2029-06-30', endReason: 'Typo', status: 'called-off' },
]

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
  const changed = async (): Promise<ClinicChange> => ({ clinicId: 5, id: null, version: 8 })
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
    calendar: async () => sampleCalendar,
    appointments: async () => sampleAppointments,
    impact: async () => sampleImpact,
    setDetails: changed,
    setStatus: changed,
    setAccreditations: changed,
    setServices: changed,
    setSchedule: changed,
    addClosure: changed,
    removeClosure: changed,
    addContact: changed,
    setContact: changed,
    prices: async () => samplePrices,
    addPrice: changed,
    changePrice: changed,
    endPrice: changed,
    withdrawPrice: changed,
    contracts: async () => ({ items: sampleContracts }),
    addContract: changed,
    endContract: changed,
  }
}
