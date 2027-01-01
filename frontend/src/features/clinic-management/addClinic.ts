import type { ApiSchemas } from '../../api/apiTypes.ts'
import { ApiProblem, describeProblem } from '../medical-requests/services/http.ts'
import { ct } from './clinicText.ts'
import type { NewClinic } from './types.ts'
import { hoursOf, type Week } from './weekForm.ts'

export type NamedReference = ApiSchemas['NamedReference']

export type NewClinicForm = { name: string; city: string; timeZoneId: string; serviceTypeIds: number[]; week: Week }
type NewClinicField = 'name' | 'city' | 'timeZoneId' | 'serviceTypeIds' | 'hours'
export type AddProblem = { fields: Partial<Record<NewClinicField, string>>; text: string | null }

const FIELDS: readonly NewClinicField[] = ['name', 'city', 'timeZoneId', 'serviceTypeIds', 'hours']

/** This browser's zones. The server knows them too, and refuses one it doesn't. */
export function timeZones(): string[] {
  const zones = Intl.supportedValuesOf('timeZone')
  return zones.includes('Asia/Manila') ? zones : ['Asia/Manila', ...zones]
}

/** What is missing; the rest is the server's to say. */
export function checkNewClinic({ name, city, week }: NewClinicForm): AddProblem['fields'] {
  return {
    ...(name.trim() ? {} : { name: ct('add.enterName') }),
    ...(city.trim() ? {} : { city: ct('add.enterCity') }),
    ...(hoursOf(week).some((period) => !period.opensAt || !period.closesAt) ? { hours: ct('hours.incomplete') } : {}),
  }
}

/** Slot length and capacity are left out: the server's usual ones apply until someone changes them. */
export const newClinicInput = ({ name, city, timeZoneId, serviceTypeIds, week }: NewClinicForm): NewClinic => ({
  name: name.trim(),
  city: city.trim(),
  timeZoneId,
  serviceTypeIds,
  hours: hoursOf(week),
})

/**
 * What to show after a failed attempt. `keepKey`: no answer came, so the next attempt must carry the same key. `unsure`: the
 * clinic may be there already, because something else was sent with a key that was used.
 */
export function addProblem(error: unknown): AddProblem & { keepKey: boolean; unsure: boolean } {
  const answered = error instanceof ApiProblem && error.kind !== 'unavailable'
  if (!answered) return { fields: {}, text: describeProblem(error), keepKey: true, unsure: false }
  if (error.code === 'name-taken') return { fields: { name: error.message }, text: null, keepKey: false, unsure: false }
  if (error.code === 'idempotency-key-reused') return { fields: {}, text: ct('add.unsure'), keepKey: false, unsure: true }
  const fields: AddProblem['fields'] = {}
  for (const field of FIELDS) {
    const messages = error.fieldErrors[field]
    if (messages?.length) fields[field] = messages.join(' ')
  }
  return { fields, text: Object.keys(fields).length > 0 ? null : error.message, keepKey: false, unsure: false }
}
