import type { ApiSchemas } from '../../../api/apiTypes.ts'
import { requestFile, requestJson } from '../../medical-requests/services/http.ts'
import { refusalNamed, type ExportedFile } from '../../workforce-readiness/services/index.ts'
import type { CertificateFilters, CertificateList, CertificateOptions, CertificatePanelData, CertificateSummary } from '../types.ts'

const BASE = '/api/peme-certificates'
const EXPORT_TIMEOUT_MS = 60_000

type Options = Omit<NonNullable<Parameters<typeof requestJson>[1]>, 'base'>

const named = <T>(answer: Promise<T>) => refusalNamed(answer, 'peme.refused')
const pemeJson = <T>(path: string, options: Options) => named(requestJson<T>(path, { ...options, base: BASE }))

export type CertificateListQuery = CertificateFilters & { sort: string; page: number; pageSize: number }

/** What the Certificates page loads. Every page of the list read is logged with the crew members on it. */
export type CertificateServices = {
  list(query: CertificateListQuery, signal?: AbortSignal): Promise<CertificateList>
  /** The tiles and charts. The server keeps them for a minute. */
  summary(signal?: AbortSignal): Promise<CertificateSummary>
  filterOptions(signal?: AbortSignal): Promise<CertificateOptions>
  /** The side panel. Every one opened is logged. */
  crew(crewId: number, signal?: AbortSignal): Promise<CertificatePanelData>
  /** The whole filtered list as a CSV file, logged before it is sent. Refused above 5,000 rows. */
  exportList(filters: CertificateFilters, sort: string): Promise<ExportedFile>
}

export const apiCertificateServices: CertificateServices = {
  list: (query, signal) => pemeJson<CertificateList>('/certificates', { query, signal }),
  summary: (signal) => pemeJson<CertificateSummary>('/certificates/summary', { signal }),
  filterOptions: (signal) => pemeJson<CertificateOptions>('/filters', { signal }),
  crew: (crewId, signal) => pemeJson<CertificatePanelData>(`/certificates/crew/${crewId}`, { signal }),
  exportList: async (filters, sort) => {
    const { blob, fileName } = await named(requestFile('/certificates/export.csv', { query: { ...filters, sort }, timeoutMs: EXPORT_TIMEOUT_MS, base: BASE }))
    return { blob, fileName: fileName ?? 'certificates.csv' }
  },
}

/** What a request for this certificate starts with (P-3): the crew member and the purpose that gives it, nothing about their record. */
export const loadCertificateRequestStart = (crewId: number, type: string, signal?: AbortSignal) =>
  pemeJson<ApiSchemas['WorkforceRequestStartView']>(`/certificates/crew/${crewId}/request-start`, { query: { type }, signal })
