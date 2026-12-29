import type { RecordFilters } from '../types.ts'
import { filterParameters } from './records.ts'
import type { TrendDates } from './recordsDashboard.ts'
import { recordsFile, type Query } from './recordsHttp.ts'

const EXPORT_TIMEOUT_MS = 60_000

export type ExportedFile = { blob: Blob; fileName: string }

/** The CSV files (decision 12), each logged before it is sent. */
export interface RecordsExportService {
  /** Throws ApiProblem with the code 'export-too-large' above 5,000 rows. */
  filtered(filters: RecordFilters, sort: string): Promise<ExportedFile>
  selected(crewIds: readonly number[], sort: string): Promise<ExportedFile>
  complianceReport(dates: TrendDates | null): Promise<ExportedFile>
}

async function download(path: string, query: Query, fallback: string): Promise<ExportedFile> {
  const { blob, fileName } = await recordsFile(path, { query, timeoutMs: EXPORT_TIMEOUT_MS })
  return { blob, fileName: fileName ?? fallback }
}

export const apiRecordsExportService: RecordsExportService = {
  filtered: (filters, sort) => download('/export.csv', { ...filterParameters(filters), sort }, 'crew-medical-records.csv'),
  selected: (crewIds, sort) => download('/export.csv', { ids: crewIds.join(','), sort }, 'crew-medical-records.csv'),
  complianceReport: (dates) => download('/compliance-report', { ...dates }, 'medical-record-compliance.csv'),
}
