import type { ApiSchemas } from '../../../api/apiTypes.ts'
import { ct } from '../clinicText.ts'
import type { ClinicAccreditation, ClinicDetail, ClinicPerson, ClinicStatus } from '../types.ts'
import { hoursOf, isIncomplete, type Week } from '../weekForm.ts'
import type { ChangeFields } from './useClinicChange.ts'

// What the dialogs hold, check and send. Pure. The server checks everything again.

const orNull = (text: string) => text.trim() || null

// ---- Details ----

export const DETAIL_FIELDS = ['name', 'city', 'address', 'phone', 'email', 'timeZoneId'] as const
export type DetailsForm = Record<(typeof DETAIL_FIELDS)[number], string>

export const detailsForm = ({ clinic, address, phone, email, timeZoneId }: ClinicDetail): DetailsForm => ({
  name: clinic.name,
  city: clinic.city,
  address: address ?? '',
  phone: phone ?? '',
  email: email ?? '',
  timeZoneId,
})

export const missingDetails = ({ name, city }: DetailsForm): ChangeFields => ({
  ...(name.trim() ? {} : { name: ct('add.enterName') }),
  ...(city.trim() ? {} : { city: ct('add.enterCity') }),
})

export const detailsInput = (form: DetailsForm) => ({
  name: form.name.trim(),
  city: form.city.trim(),
  address: orNull(form.address),
  phone: orNull(form.phone),
  email: orNull(form.email),
  timeZoneId: form.timeZoneId,
})

// ---- Status ----

/** The two switches of a status. An inactive clinic keeps its accreditation, as it was. */
export function switchesFor(target: ClinicStatus, current: ClinicStatus): { active: boolean; accredited: boolean } {
  return { active: target !== 'inactive', accredited: target === 'active' || (target === 'inactive' && current === 'active') }
}

// ---- Accreditations ----

export type AccreditationForm = { /** Only to tell the rows apart. */ row: number; code: string; name: string; number: string; expiresOn: string }

export const accreditationForms = (list: readonly ClinicAccreditation[]): AccreditationForm[] =>
  list.map(({ code, name, number, expiresOn }, row) => ({ row, code, name, number: number ?? '', expiresOn: expiresOn ?? '' }))

export const newAccreditation = (rows: readonly AccreditationForm[]): AccreditationForm => ({
  row: Math.max(-1, ...rows.map(({ row }) => row)) + 1,
  code: '',
  name: '',
  number: '',
  expiresOn: '',
})

export const missingAccreditations = (rows: readonly AccreditationForm[]): ChangeFields =>
  rows.some(({ code, name }) => !code.trim() || !name.trim()) ? { accreditations: ct('accreditations.incomplete') } : {}

export const accreditationsInput = (rows: readonly AccreditationForm[]): ApiSchemas['ClinicAccreditationInput'][] =>
  rows.map(({ code, name, number, expiresOn }) => ({ code: code.trim(), name: name.trim(), number: orNull(number), expiresOn: expiresOn || null }))

// ---- Contacts ----

export const CONTACT_FIELDS = ['name', 'title', 'email', 'phone'] as const
export type ContactForm = Record<(typeof CONTACT_FIELDS)[number], string> & { isActive: boolean }

export const contactForm = (contact: ClinicPerson | null): ContactForm => ({
  name: contact?.name ?? '',
  title: contact?.title ?? '',
  email: contact?.email ?? '',
  phone: contact?.phone ?? '',
  isActive: contact?.isActive ?? true,
})

export const contactInput = ({ name, title, email, phone, isActive }: ContactForm) => ({
  name: name.trim(),
  title: orNull(title),
  email: orNull(email),
  phone: orNull(phone),
  isActive,
})

// ---- The week ----

/** The numbers as typed. */
export type WeekForm = { week: Week; slotLength: string; capacity: string }

const wholeNumber = (text: string) => (/^\d{1,4}$/.test(text.trim()) ? Number(text) : null)

export const missingWeek = ({ week, slotLength, capacity }: WeekForm): ChangeFields => ({
  ...(isIncomplete(week) ? { hours: ct('hours.incomplete') } : {}),
  ...(wholeNumber(slotLength) === null ? { slotLengthMinutes: ct('week.wholeNumber') } : {}),
  ...(wholeNumber(capacity) === null ? { capacityPerSlot: ct('week.wholeNumber') } : {}),
})

export const weekInput = ({ week, slotLength, capacity }: WeekForm) => ({
  hours: hoursOf(week),
  slotLengthMinutes: wholeNumber(slotLength),
  capacityPerSlot: wholeNumber(capacity),
})
