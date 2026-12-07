import { useEffect, useState } from 'react'
import type { RequestTabId } from '../features/medical-requests/types/requestDetail.ts'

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
  | { kind: 'request'; id: number; tab: string | null }
  /** `/medical-requests/mine`: My Requests (a placeholder until the list is built). */
  | { kind: 'my-requests' }
  /** Any other address: the menu decides the page. */
  | { kind: 'menu' }

export const appPaths = {
  submitted: (id: number) => `/medical-requests/${id}/submitted`,
  request: (id: number) => `/medical-requests/${id}`,
  /** A tab of the detail page; Overview has the request's own address. */
  requestTab: (id: number, tab: RequestTabId) => (tab === 'overview' ? `/medical-requests/${id}` : `/medical-requests/${id}/${tab}`),
  myRequests: '/medical-requests/mine',
  home: '/',
} as const

const ID = '([1-9][0-9]{0,8})'
const SUBMITTED = new RegExp(`^/medical-requests/${ID}/submitted/?$`)
const REQUEST = new RegExp(`^/medical-requests/${ID}(?:/([a-z][a-z-]{0,39}))?/?$`)
const MY_REQUESTS = /^\/medical-requests\/mine\/?$/

/** The route of an address's path. */
export function readRoute(pathname: string = window.location.pathname): AppRoute {
  const submitted = SUBMITTED.exec(pathname)
  if (submitted) {
    return { kind: 'submitted', id: Number(submitted[1]) }
  }
  const request = REQUEST.exec(pathname)
  if (request) {
    return { kind: 'request', id: Number(request[1]), tab: request[2] ?? null }
  }
  if (MY_REQUESTS.test(pathname)) {
    return { kind: 'my-requests' }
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
