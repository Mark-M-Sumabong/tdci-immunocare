import { useEffect, useState } from 'react'
import type { RequestTabId } from '../features/medical-requests/types/requestDetail.ts'

/**
 * The list a request was opened from, when it isn't My Requests (medical-request-approvals.md, A6). Carried on the
 * detail address as `?from=`, so the breadcrumb and Back to List lead back to it, also after a reload.
 */
export type RequestOrigin = 'approvals'

/**
 * The few pages that have their own address (section 14.15). There is no router package: everything else is still
 * chosen by menu key at `/` (with `?draft=` for a draft).
 */
export type AppRoute =
  /** `/medical-requests/{id}/submitted`: a request's confirmation after submitting. */
  | { kind: 'submitted'; id: number }
  /**
   * `/medical-requests/{id}` and `/medical-requests/{id}/{tab}`: the request's detail page. `tab` is the address's
   * segment as written (null for the Overview address); the page checks it against the viewer's tabs.
   */
  | { kind: 'request'; id: number; tab: string | null; from: RequestOrigin | null }
  /** `/medical-requests/mine`: My Requests. */
  | { kind: 'my-requests' }
  /** `/medical-requests/approvals`: the requests waiting for the user's approval. */
  | { kind: 'approvals' }
  /** Any other address: the menu decides the page. */
  | { kind: 'menu' }

const fromQuery = (from: RequestOrigin | null | undefined) => (from ? `?from=${from}` : '')

export const appPaths = {
  submitted: (id: number) => `/medical-requests/${id}/submitted`,
  /** The detail page; `from` when it was opened from a list other than My Requests. */
  request: (id: number, from?: RequestOrigin | null) => `/medical-requests/${id}${fromQuery(from)}`,
  /** A tab of the detail page; Overview has the request's own address. */
  requestTab: (id: number, tab: RequestTabId, from?: RequestOrigin | null) =>
    `${tab === 'overview' ? `/medical-requests/${id}` : `/medical-requests/${id}/${tab}`}${fromQuery(from)}`,
  myRequests: '/medical-requests/mine',
  approvals: '/medical-requests/approvals',
  home: '/',
} as const

const ID = '([1-9][0-9]{0,8})'
const SUBMITTED = new RegExp(`^/medical-requests/${ID}/submitted/?$`)
const REQUEST = new RegExp(`^/medical-requests/${ID}(?:/([a-z][a-z-]{0,39}))?/?$`)
const MY_REQUESTS = /^\/medical-requests\/mine\/?$/
const APPROVALS = /^\/medical-requests\/approvals\/?$/

/** The route of an address (its path, and `?from=` on a request's). */
export function readRoute(pathname: string = window.location.pathname, search: string = window.location.search): AppRoute {
  const submitted = SUBMITTED.exec(pathname)
  if (submitted) {
    return { kind: 'submitted', id: Number(submitted[1]) }
  }
  const request = REQUEST.exec(pathname)
  if (request) {
    const from = new URLSearchParams(search).get('from') === 'approvals' ? 'approvals' : null
    return { kind: 'request', id: Number(request[1]), tab: request[2] ?? null, from }
  }
  if (MY_REQUESTS.test(pathname)) {
    return { kind: 'my-requests' }
  }
  if (APPROVALS.test(pathname)) {
    return { kind: 'approvals' }
  }
  return { kind: 'menu' }
}

/** Fired after navigate() changes the address (pushState and replaceState don't fire popstate). */
const CHANGED = 'app-route-changed'

/**
 * Opens an address in the app. `replace` swaps the current history entry instead of adding one, e.g. after a
 * submission, so Back never returns to the editable wizard.
 */
export function navigate(path: string, options: { replace?: boolean } = {}): void {
  if (options.replace) {
    window.history.replaceState(null, '', path)
  } else {
    window.history.pushState(null, '', path)
  }
  window.dispatchEvent(new Event(CHANGED))
}

/** The current route, kept up to date with navigate() and the browser's Back and Forward. */
export function useAppRoute(): AppRoute {
  const [route, setRoute] = useState(readRoute)
  useEffect(() => {
    const update = () => setRoute(readRoute())
    window.addEventListener('popstate', update)
    window.addEventListener(CHANGED, update)
    return () => {
      window.removeEventListener('popstate', update)
      window.removeEventListener(CHANGED, update)
    }
  }, [])
  return route
}
