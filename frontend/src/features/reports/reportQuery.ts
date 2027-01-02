import { addMonths, isIsoMonth } from '../../components/calendar/calendarDates.ts'
import type { ReportClinics, ReportMonths, ReportOptions } from './types.ts'

// The page's filters, kept in its address, and the months they stand for. Pure.

export const REPORT_PERIODS = ['last-3', 'last-6', 'last-12', 'this-month', 'custom'] as const
export type ReportPeriod = (typeof REPORT_PERIODS)[number]
const DEFAULT_PERIOD = 'last-6'

export type ReportQuery = {
  period: ReportPeriod
  /** The chosen months; empty unless the period is custom. */
  from: string
  to: string
  purposeId: number | null
  clinicId: number | null
}

const readId = (value: string | null) => (value && /^[1-9]\d{0,8}$/.test(value) ? Number(value) : null)

/** Anything unknown falls back, so an old or hand-edited link still opens a report. */
export function readReportQuery(search: string): ReportQuery {
  const params = new URLSearchParams(search)
  const [from, to] = [params.get('from') ?? '', params.get('to') ?? '']
  const custom = isIsoMonth(from) && isIsoMonth(to) && from <= to
  const period = REPORT_PERIODS.find((known) => known !== 'custom' && known === params.get('period')) ?? DEFAULT_PERIOD
  return {
    period: custom ? 'custom' : period,
    from: custom ? from : '',
    to: custom ? to : '',
    purposeId: readId(params.get('purpose')),
    clinicId: readId(params.get('clinic')),
  }
}

/** The address's query, without what is at its default. A period like "last 6" stays one, so a saved link moves along. */
export function writeReportQuery(query: ReportQuery): string {
  const params = new URLSearchParams()
  if (query.period === 'custom') {
    params.set('from', query.from)
    params.set('to', query.to)
  } else if (query.period !== DEFAULT_PERIOD) {
    params.set('period', query.period)
  }
  if (query.purposeId) params.set('purpose', String(query.purposeId))
  if (query.clinicId) params.set('clinic', String(query.clinicId))
  return params.toString()
}

const FULL_MONTHS = { 'last-3': 3, 'last-6': 6, 'last-12': 12 } as const

/** The months a period stands for, counted from the company's month, not this computer's. */
export function monthsOf(query: ReportQuery, thisMonth: string): ReportMonths {
  if (query.period === 'custom') return { from: query.from, to: query.to }
  if (query.period === 'this-month') return { from: thisMonth, to: thisMonth }
  return { from: addMonths(thisMonth, -FULL_MONTHS[query.period]), to: addMonths(thisMonth, -1) }
}

type Limits = Pick<ReportOptions, 'thisMonth' | 'earliestMonth' | 'maxMonths'>

/** A period that starts in `from`. The last month follows when it would be before it, or too far after it. */
export function startingIn(from: string, to: string, { thisMonth, maxMonths }: Limits): ReportMonths {
  const last = [addMonths(from, maxMonths - 1), thisMonth].sort()[0]
  return { from, to: to < from ? from : to > last ? last : to }
}

/** Every month from `from` to `to`, newest first. */
export function monthsBetween(from: string, to: string): string[] {
  const months: string[] = []
  for (let month = to; month >= from; month = addMonths(month, -1)) months.push(month)
  return months
}

/** The months a period that starts in `from` may end in, newest first. */
export const endMonths = (from: string, limits: Limits) => monthsBetween(from, startingIn(from, limits.thisMonth, limits).to)

/** Round steps for an axis of counts, from 0 to at least `largest`, and never a part of a request. */
export function countTicks(largest: number): number[] {
  const power = 10 ** Math.floor(Math.log10(Math.max(largest, 1) / 4))
  const step = Math.max(1, [1, 2, 5, 10].map((n) => n * power).find((n) => n * 4 >= largest) ?? 1)
  return Array.from({ length: Math.max(1, Math.ceil(largest / step)) + 1 }, (_, i) => i * step)
}

/** Where an amount goes on a chart: its whole part is enough to draw, and the chart shows the server's own text. */
export const drawnAmount = (amount: string) => Number.parseInt(amount, 10)

export const CLINIC_SORTS = ['completed', 'name', 'on-time', 'clinic-days', 'turnaround'] as const
export type ClinicSort = (typeof CLINIC_SORTS)[number]
type Clinic = ReportClinics['clinics'][number]

const clinicOrder: Record<ClinicSort, (clinic: Clinic) => number> = {
  completed: ({ completed }) => -completed,
  name: () => 0,
  'on-time': ({ onTime }) => -(onTime.onTimePercent ?? -1),
  'clinic-days': ({ clinicDays }) => clinicDays ?? Number.MAX_VALUE,
  turnaround: ({ turnaroundDays }) => turnaroundDays ?? Number.MAX_VALUE,
}

/** Best first. Those with too few requests to compare stay last, and a clinic without the figure comes after those with one. */
export function sortClinics(clinics: readonly Clinic[], sort: ClinicSort, minimumRequests: number): Clinic[] {
  const few = (clinic: Clinic) => Number(clinic.completed < minimumRequests)
  const order = clinicOrder[sort]
  return [...clinics].sort((a, b) => few(a) - few(b) || order(a) - order(b) || a.name.localeCompare(b.name))
}
