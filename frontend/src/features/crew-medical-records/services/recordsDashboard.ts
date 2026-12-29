import type { RecordsDashboard } from '../types.ts'
import { recordsJson } from './recordsHttp.ts'

export type TrendDates = { from: string; to: string }

/** The tiles, compliance, bars and insights (decision 10). The server keeps them for a minute. */
export interface RecordsDashboardService {
  /** Without dates, the last 30 days on the company's calendar. */
  get(dates: TrendDates | null, signal?: AbortSignal): Promise<RecordsDashboard>
}

export const apiRecordsDashboardService: RecordsDashboardService = {
  get: (dates, signal) => recordsJson<RecordsDashboard>('/dashboard', { query: { ...dates }, signal }),
}
