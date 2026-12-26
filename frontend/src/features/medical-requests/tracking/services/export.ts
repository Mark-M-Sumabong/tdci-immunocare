import { requestFile } from '../../services/http.ts'
import type { TrackingFilters, TrackingScope } from '../types.ts'
import { filterParameters } from './requestList.ts'

/** An export reads and writes up to 5,000 rows, so it gets longer than the other calls. */
const EXPORT_TIMEOUT_MS = 60_000

export type ExportedFile = { blob: Blob; fileName: string }

/** The list as a CSV file (decision 9), logged with its filters and number of rows. */
export interface TrackingExportService {
  /** Every row of the filters. Throws ApiProblem with the code 'export-too-large' above 5,000 rows. */
  filtered(filters: TrackingFilters, sort: string, signal?: AbortSignal): Promise<ExportedFile>
  /** The given requests, at most 200, that are in the scope. */
  selected(scope: TrackingScope, ids: readonly number[], sort: string, signal?: AbortSignal): Promise<ExportedFile>
}

async function download(query: Record<string, string | number | null | undefined>, signal?: AbortSignal): Promise<ExportedFile> {
  const { blob, fileName } = await requestFile('/export.csv', { query, signal, timeoutMs: EXPORT_TIMEOUT_MS })
  return { blob, fileName: fileName ?? 'medical-requests.csv' }
}

export const apiTrackingExportService: TrackingExportService = {
  filtered: (filters, sort, signal) => download({ ...filterParameters(filters), sort }, signal),
  selected: (scope, ids, sort, signal) => download({ scope, ids: ids.join(','), sort }, signal),
}
