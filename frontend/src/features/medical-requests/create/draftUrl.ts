/**
 * The draft being edited is kept in the address (`?draft=1012`), so reloading the page or sharing the link with
 * yourself reopens it. The app has no URL router (pages are chosen by menu key); App opens Create Request when it
 * starts with this parameter.
 */
const PARAM = 'draft'

/** The draft id in the address, or null. */
export function readDraftIdFromUrl(): number | null {
  const value = new URLSearchParams(window.location.search).get(PARAM)
  if (value === null || !/^\d{1,9}$/.test(value)) {
    return null
  }
  const id = Number(value)
  return id > 0 ? id : null
}

/** Puts the draft id in the address (or removes it), without adding a history entry. */
export function writeDraftIdToUrl(id: number | null): void {
  const url = new URL(window.location.href)
  if (id === null) {
    url.searchParams.delete(PARAM)
  } else {
    url.searchParams.set(PARAM, String(id))
  }
  if (url.href !== window.location.href) {
    window.history.replaceState(window.history.state, '', url)
  }
}
