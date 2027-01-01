import type { ApiSchemas } from '../../api/apiTypes.ts'
import { changeProblem } from './changeProblem.ts'
import { ct } from './clinicText.ts'
import type { NewClinic } from './types.ts'
import { hoursOf, isIncomplete, type Week } from './weekForm.ts'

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

export const ZONES = timeZones().map((zone) => ({ value: zone, label: zone.replaceAll('_', ' ') }))

/** What is missing; the rest is the server's to say. */
export function checkNewClinic({ name, city, week }: NewClinicForm): AddProblem['fields'] {
  return {
    ...(name.trim() ? {} : { name: ct('add.enterName') }),
    ...(city.trim() ? {} : { city: ct('add.enterCity') }),
    ...(isIncomplete(week) ? { hours: ct('hours.incomplete') } : {}),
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
  const { fields, text, keepKey, code } = changeProblem(error, FIELDS)
  const unsure = code === 'idempotency-key-reused'
  return { fields, text: unsure ? ct('add.unsure') : text, keepKey, unsure }
}
