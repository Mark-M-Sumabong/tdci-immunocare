import { t } from '../../../i18n/i18n.ts'
import type { DeploymentStatus, IsoDate } from '../types/medicalRequest.ts'

const dateFormat = new Intl.DateTimeFormat('en', { month: 'short', day: 'numeric', year: 'numeric', timeZone: 'UTC' })

/** "2026-03-15" → "Mar 15, 2026". The date has no time zone, so it is formatted as UTC to keep the same day. */
export function formatDate(date: IsoDate): string {
  const parsed = new Date(`${date}T00:00:00Z`)
  return Number.isNaN(parsed.getTime()) ? date : dateFormat.format(parsed)
}

/** "MV Ocean Star / Joining – Mar 15, 2026" (translated; the API's `label` is only the English fallback). */
export function formatDeployment(deployment: { vesselName: string; status: DeploymentStatus; joiningDate: IsoDate }): string {
  return t(`medicalRequests.create.details.deployment.${deployment.status}`, {
    vessel: deployment.vesselName,
    date: formatDate(deployment.joiningDate),
  })
}
