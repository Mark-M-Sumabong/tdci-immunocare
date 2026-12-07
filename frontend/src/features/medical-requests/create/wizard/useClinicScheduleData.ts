import { useCallback, useEffect, useRef, useState } from 'react'
import type { MedicalRequestServices } from '../../services/index.ts'
import { describeProblem } from '../../services/http.ts'
import type { DaySlots, MonthAvailability, ScheduleWarning } from '../../types/medicalRequest.ts'

/** A cached answer: the data, or why it failed. Missing from the cache means it is loading (or not asked yet). */
export type Cached<T> = { data: T; error: null } | { data: null; error: string }

/** The clinic list's search text and filters, kept while the user moves between steps. */
export type ClinicSearch = { text: string; city: string | null; accreditation: string | null }

export const EMPTY_CLINIC_SEARCH: ClinicSearch = { text: '', city: null, accreditation: null }

/** Step 3's data that isn't a saved value: the API's warnings, the list's search, the calendar and its cache. */
export type ClinicScheduleData = {
  /** The warnings the API worked out for the schedule last saved or tried; cleared when the schedule changes. */
  warnings: ScheduleWarning[]
  setWarnings: (warnings: ScheduleWarning[]) => void
  search: ClinicSearch
  setSearch: (search: ClinicSearch) => void
  /** The month the calendar shows ("yyyy-MM"); null until the user moves it (it then follows the chosen date). */
  calendarMonth: string | null
  setCalendarMonth: (month: string | null) => void
  /** Set when choosing another clinic cleared the date and time. */
  scheduleNotice: string | null
  setScheduleNotice: (notice: string | null) => void
  /** The month's day statuses, cached per clinic, month and draft; undefined while loading. */
  availability: (clinicId: number, month: string) => Cached<MonthAvailability> | undefined
  /** The day's slots, cached per clinic, date and draft; undefined while loading. */
  slots: (clinicId: number, date: string) => Cached<DaySlots> | undefined
  /** Starts loading what isn't cached yet (call from an effect). */
  loadAvailability: (clinicId: number, month: string) => void
  loadSlots: (clinicId: number, date: string) => void
  /** Forgets a clinic's cached days and slots, e.g. after its slot was taken by someone else. */
  refresh: (clinicId: number) => void
}

/**
 * Holds Step 3's screen data for the whole wizard (MedicalRequestFormProvider), so going back to Step 2 and forward
 * again keeps the search, the calendar and what was loaded. Availability and slots are asked once per clinic, month
 * or date, and draft (the draft adds its joining-date limit and leaves out its own booking).
 */
export function useClinicScheduleData(services: MedicalRequestServices, draftId: number | null): ClinicScheduleData {
  const [warnings, setWarnings] = useState<ScheduleWarning[]>([])
  const [search, setSearch] = useState<ClinicSearch>(EMPTY_CLINIC_SEARCH)
  const [calendarMonth, setCalendarMonth] = useState<string | null>(null)
  const [scheduleNotice, setScheduleNotice] = useState<string | null>(null)
  const [cache, setCache] = useState<Record<string, Cached<MonthAvailability> | Cached<DaySlots>>>({})
  const inFlight = useRef(new Map<string, AbortController>())
  // Keys asked for (loading or cached), kept in step with every change so a reload right after refresh() isn't skipped.
  const requested = useRef(new Set<string>())

  // Stop whatever is still loading when the wizard closes.
  useEffect(() => {
    const requests = inFlight.current
    return () => requests.forEach((controller) => controller.abort())
  }, [])

  const availabilityKey = (clinicId: number, month: string) => `${clinicId}|month|${month}|${draftId ?? ''}`
  const slotsKey = (clinicId: number, date: string) => `${clinicId}|date|${date}|${draftId ?? ''}`

  const load = useCallback(<T extends MonthAvailability | DaySlots>(key: string, fetch: (signal: AbortSignal) => Promise<T>) => {
    if (requested.current.has(key)) {
      return
    }
    requested.current.add(key)
    const controller = new AbortController()
    inFlight.current.set(key, controller)
    fetch(controller.signal).then(
      (data) => setCache((previous) => ({ ...previous, [key]: { data, error: null } })),
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setCache((previous) => ({ ...previous, [key]: { data: null, error: describeProblem(error) } }))
        }
      },
    ).finally(() => {
      if (inFlight.current.get(key) === controller) {
        inFlight.current.delete(key)
      }
    })
  }, [])

  const loadAvailability = useCallback(
    (clinicId: number, month: string) =>
      load(`${clinicId}|month|${month}|${draftId ?? ''}`, (signal) => services.lookups.clinicAvailability(clinicId, month, draftId, signal)),
    [load, services, draftId],
  )
  const loadSlots = useCallback(
    (clinicId: number, date: string) =>
      load(`${clinicId}|date|${date}|${draftId ?? ''}`, (signal) => services.lookups.clinicSlots(clinicId, date, draftId, signal)),
    [load, services, draftId],
  )

  return {
    warnings,
    setWarnings,
    search,
    setSearch,
    calendarMonth,
    setCalendarMonth,
    scheduleNotice,
    setScheduleNotice,
    availability: (clinicId, month) => cache[availabilityKey(clinicId, month)] as Cached<MonthAvailability> | undefined,
    slots: (clinicId, date) => cache[slotsKey(clinicId, date)] as Cached<DaySlots> | undefined,
    loadAvailability,
    loadSlots,
    refresh: (clinicId) => {
      const prefix = `${clinicId}|`
      requested.current.forEach((key) => {
        if (key.startsWith(prefix)) {
          requested.current.delete(key)
        }
      })
      inFlight.current.forEach((controller, key) => {
        if (key.startsWith(prefix)) {
          controller.abort()
          inFlight.current.delete(key)
        }
      })
      setCache((previous) => Object.fromEntries(Object.entries(previous).filter(([key]) => !key.startsWith(prefix))))
    },
  }
}
