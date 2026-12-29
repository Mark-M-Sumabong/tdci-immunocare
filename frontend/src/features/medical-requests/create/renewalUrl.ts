/**
 * Request Renewal (crew-medical-records.md, C-3): `/?renew=8` opens the wizard with that crew member and the purpose
 * that renews their record. Without it the wizard opens as always.
 */
const PARAM = 'renew'

/** The crew member whose record is renewed, or null. A saved draft in the address wins. */
export function readRenewalFromUrl(search: string = window.location.search): number | null {
  const params = new URLSearchParams(search)
  const value = params.get(PARAM)
  return value !== null && /^[1-9]\d{0,8}$/.test(value) && !params.has('draft') ? Number(value) : null
}

/** Puts the crew member in the address (or removes them), without adding a history entry. */
export function writeRenewalToUrl(crewId: number | null): void {
  const url = new URL(window.location.href)
  if (crewId === null) url.searchParams.delete(PARAM)
  else url.searchParams.set(PARAM, String(crewId))
  if (url.href !== window.location.href) window.history.replaceState(window.history.state, '', url)
}
