import { useEffect, useState } from 'react'
import { EMPTY_FILTER_QUERY, type FilterQuery } from '../../../../../components/data/filterQuery.ts'
import { useFilterQuery } from '../../../../../hooks/useFilterQuery.ts'
import { ApiProblem, describeProblem } from '../../../services/http.ts'
import { useLoad, type LoadState, type Loaded } from '../../useRequestDetail.ts'
import { CHECK_RUNNING } from './services/integrityService.ts'
import type { AuditServices } from './services/index.ts'
import type { AccessLogData, AuditPage, IntegrityView, VersionsData } from './types.ts'

export type AuditEventsState = {
  /** The first load's state; once a page has loaded, it stays here while the next one loads (`busy`). */
  state: LoadState<AuditPage>
  busy: boolean
  filters: FilterQuery
  setFilters: (value: FilterQuery) => void
  /** True after a linked filter was refused (400) and dropped. */
  dropped: boolean
  retry: () => void
  refresh: () => void
}

type Answer = { key: string; state: LoadState<AuditPage> }

function failure(error: unknown): LoadState<never> {
  if (error instanceof ApiProblem && error.kind === 'not-found') {
    return { kind: 'not-found' }
  }
  if (error instanceof ApiProblem && error.kind === 'forbidden') {
    return { kind: 'forbidden' }
  }
  return { kind: 'error', message: describeProblem(error) }
}

/**
 * The event list, with its filters in the address (`?category=&from=&to=&q=&page=`) so a filtered view can be linked.
 * Another page or filter keeps the current rows on screen, dimmed, until the answer comes. A filter the server refuses
 * (400: a category this viewer can't use, from an older or someone else's link) is dropped from the address and the
 * list loads again without it, with a note, instead of an error.
 */
export function useAuditEvents(id: number, enabled: boolean, services: AuditServices): AuditEventsState {
  const [filters, setFilters] = useFilterQuery()
  const [attempt, setAttempt] = useState(0)
  const [answer, setAnswer] = useState<Answer | null>(null)
  // The last page loaded for this request, kept on screen while another page or filter loads.
  const [last, setLast] = useState<{ id: number; value: AuditPage } | null>(null)
  const [dropped, setDropped] = useState(false)
  const key = `${id}|${filters.category}|${filters.from}|${filters.to}|${filters.search}|${filters.page}|${attempt}`

  useEffect(() => {
    if (!enabled) {
      return
    }
    const controller = new AbortController()
    services.auditTrail.list(id, filters, controller.signal).then(
      (value) => {
        setAnswer({ key, state: { kind: 'loaded', value } })
        setLast({ id, value })
      },
      (error: unknown) => {
        if (controller.signal.aborted) {
          return
        }
        if (error instanceof ApiProblem && error.kind === 'validation' && (filters.category || filters.from || filters.to)) {
          setDropped(true)
          setFilters({ ...EMPTY_FILTER_QUERY, search: filters.search })
          return
        }
        setAnswer({ key, state: failure(error) })
      },
    )
    return () => controller.abort()
    // The key names everything the load depends on.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, enabled])

  const current = answer?.key === key ? answer.state : null
  const shown = last?.id === id ? last.value : null
  const state: LoadState<AuditPage> = current ?? (shown ? { kind: 'loaded', value: shown } : { kind: 'loading' })
  return {
    state,
    busy: shown !== null && current === null,
    filters,
    setFilters: (value) => {
      setDropped(false)
      setFilters(value)
    },
    dropped,
    retry: () => {
      setLast(null)
      setAttempt((count) => count + 1)
    },
    refresh: () => setAttempt((count) => count + 1),
  }
}

/** Every version of the request, newest first. */
export function useVersions(id: number, enabled: boolean, services: AuditServices): Loaded<VersionsData> {
  return useLoad<VersionsData>(`audit-versions:${id}`, enabled, (signal) => services.versions.list(id, signal))
}

/** One page of the access log; asked for only when the viewer has ViewAccessLog (the API answers 404 otherwise). */
export function useAccessLog(id: number, enabled: boolean, page: number, services: AuditServices): Loaded<AccessLogData> {
  return useLoad<AccessLogData>(`audit-access-log:${id}:${page}`, enabled, (signal) => services.accessLog.page(id, page, signal))
}

export type IntegrityState = {
  loaded: Loaded<IntegrityView>
  /** The answer of the last "Verify now", shown instead of the loaded check. */
  verified: IntegrityView | null
  verifying: boolean
  verifyError: string | null
  verify: () => void
}

/** The client's latest integrity check, and "Verify now" for a viewer with VerifyAuditIntegrity. */
export function useIntegrity(enabled: boolean, services: AuditServices): IntegrityState {
  const loaded = useLoad<IntegrityView>('audit-integrity', enabled, (signal) => services.integrity.latest(signal))
  const [verified, setVerified] = useState<IntegrityView | null>(null)
  const [verifying, setVerifying] = useState(false)
  const [verifyError, setVerifyError] = useState<string | null>(null)
  return {
    loaded,
    verified,
    verifying,
    verifyError,
    verify: () => {
      if (verifying) {
        return
      }
      setVerifying(true)
      setVerifyError(null)
      services.integrity.verify().then(
        (value) => {
          setVerified(value)
          setVerifying(false)
        },
        (error: unknown) => {
          setVerifying(false)
          setVerifyError(error instanceof ApiProblem && error.code === CHECK_RUNNING ? CHECK_RUNNING : describeProblem(error))
        },
      )
    },
  }
}

export type AuditTrailTabState = {
  events: AuditEventsState
  versions: Loaded<VersionsData>
  /** Null without ViewAccessLog: the rail leaves the card out and nothing is asked for. */
  accessLog: {
    log: Loaded<AccessLogData>
    page: number
    expanded: boolean
    setPage: (page: number) => void
    setExpanded: (expanded: boolean) => void
  } | null
  integrity: IntegrityState
  canVerify: boolean
  /** Loads the list, versions and access log again, keeping them on screen (after an action on the request). */
  refresh: () => void
}

export type AuditPermissions = { canViewAccessLog: boolean; canVerify: boolean }

/**
 * The Audit Trail tab's data. The tab calls it, so it runs only while the tab is open, and the filters are read from
 * the address each time the tab opens. Each read is written to the access log by the API, so there is no polling and no
 * reload on returning to the window: only opening the tab, the filters, and a refresh after an action load it again.
 */
export function useAuditTrailTab(id: number, services: AuditServices, permissions: AuditPermissions): AuditTrailTabState {
  const events = useAuditEvents(id, true, services)
  const versions = useVersions(id, true, services)
  const [accessPage, setAccessPage] = useState(1)
  const [expanded, setExpanded] = useState(false)
  const log = useAccessLog(id, permissions.canViewAccessLog, accessPage, services)
  const integrity = useIntegrity(true, services)
  return {
    events,
    versions,
    accessLog: permissions.canViewAccessLog
      ? {
          log,
          page: accessPage,
          expanded,
          setPage: setAccessPage,
          setExpanded: (value) => {
            setExpanded(value)
            if (!value) {
              setAccessPage(1)
            }
          },
        }
      : null,
    integrity,
    canVerify: permissions.canVerify,
    refresh: () => {
      events.refresh()
      versions.refresh()
      log.refresh()
    },
  }
}
