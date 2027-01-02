import i18next, { type TOptions } from 'i18next'
import { clinicsEn } from '../features/clinic-management/i18n/en.ts'
import { crewMedicalRecordsEn } from '../features/crew-medical-records/i18n/en.ts'
import { medicalRequestsEn } from '../features/medical-requests/i18n/en.ts'
import { notificationsEn } from '../features/notifications/i18n/en.ts'
import { pemeEn } from '../features/peme-certificates/i18n/en.ts'
import { reportsEn } from '../features/reports/i18n/en.ts'
import { workforceEn } from '../features/workforce-readiness/i18n/en.ts'
import { appEn } from './app.en.ts'

/**
 * Screen texts by key (i18next). English is the only language so far; features add their texts under their own
 * namespace-like prefix (e.g. `medicalRequests.create.*`). Initialised synchronously at import, so `t` works on the
 * first render. Older screens still have their texts inline and move here as they are touched.
 */
const i18n = i18next.createInstance()

void i18n.init({
  lng: 'en',
  fallbackLng: 'en',
  initAsync: false,
  // React escapes text itself.
  interpolation: { escapeValue: false },
  resources: {
    en: {
      translation: {
        app: appEn,
        clinics: clinicsEn,
        crewMedicalRecords: crewMedicalRecordsEn,
        medicalRequests: medicalRequestsEn,
        notifications: notificationsEn,
        peme: pemeEn,
        reports: reportsEn,
        workforce: workforceEn,
      },
    },
  },
})

/** The text for a key, with {{placeholders}} filled from `options`. */
export function t(key: string, options?: TOptions): string {
  return i18n.t(key, options ?? {}) as string
}

/** Whether a key has a text (e.g. a recommendation code the screen may not know yet). */
export function hasText(key: string): boolean {
  return i18n.exists(key)
}

export default i18n
