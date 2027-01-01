import type { ComplianceScope } from '../compliance/types.ts'
import type { ExportedFile } from './recordsExport.ts'
import { recordsFile } from './recordsHttp.ts'

const EXPORT_TIMEOUT_MS = 60_000

/** The report's files (H2), each logged before it is sent. */
export interface ComplianceExportService {
  /** Throws ApiProblem with the code 'export-too-large' above 5,000 crew. */
  csv(scope: ComplianceScope): Promise<ExportedFile>
  pdf(scope: ComplianceScope): Promise<ExportedFile>
}

async function download(kind: 'csv' | 'pdf', scope: ComplianceScope): Promise<ExportedFile> {
  const { blob, fileName } = await recordsFile(`/compliance/export.${kind}`, { query: { ...scope }, timeoutMs: EXPORT_TIMEOUT_MS })
  return { blob, fileName: fileName ?? `compliance-report.${kind}` }
}

export const apiComplianceExportService: ComplianceExportService = { csv: (scope) => download('csv', scope), pdf: (scope) => download('pdf', scope) }
