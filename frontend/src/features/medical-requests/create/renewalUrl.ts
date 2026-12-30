/**
 * Two addresses open the wizard for a crew member; without either it opens as always:
 * - `/?renew=8`, Request Renewal (crew-medical-records.md, C-3): the purpose that renews their record, linked to it.
 * - `/?for=8`, from Workforce Readiness (workforce-readiness.md, W-4): the crew member and purpose only, no record.
 *   With `&certificate=VACCINATION`, from PEME & Certificates (peme-certificates.md, P-3): the purpose that gives it.
 */
export const START_PARAMS = ['renew', 'for'] as const

export type WizardStartKind = (typeof START_PARAMS)[number]
export type WizardStart = { kind: WizardStartKind; crewId: number; certificate?: string }

const CERTIFICATE = 'certificate'

/** How the wizard starts, or null. A saved draft in the address wins, then a renewal. */
export function readWizardStart(search: string = window.location.search): WizardStart | null {
  const params = new URLSearchParams(search)
  const kind = START_PARAMS.find((param) => params.has(param))
  const value = kind ? params.get(kind) : null
  if (!kind || !value || !/^[1-9]\d{0,8}$/.test(value) || params.has('draft')) return null
  const certificate = kind === 'for' ? params.get(CERTIFICATE) : null
  return { kind, crewId: Number(value), ...(certificate && /^[A-Z_]{1,40}$/.test(certificate) ? { certificate } : {}) }
}

export const wizardStartQuery = ({ kind, crewId, certificate }: WizardStart) => `?${kind}=${crewId}${certificate ? `&${CERTIFICATE}=${certificate}` : ''}`

/** Puts the start in the address (or removes it), without adding a history entry. */
export function writeWizardStart(start: WizardStart | null): void {
  const url = new URL(window.location.href)
  for (const param of [...START_PARAMS, CERTIFICATE]) url.searchParams.delete(param)
  if (start) url.searchParams.set(start.kind, String(start.crewId))
  if (start?.certificate) url.searchParams.set(CERTIFICATE, start.certificate)
  if (url.href !== window.location.href) window.history.replaceState(window.history.state, '', url)
}
