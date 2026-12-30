import type { ApiSchemas } from '../../../api/apiTypes.ts'
import { requestFile, requestJson } from '../../medical-requests/services/http.ts'
import { refusalNamed, type ExportedFile } from '../../workforce-readiness/services/index.ts'
import type {
  CertificateFilters,
  CertificateList,
  CertificateOptions,
  CertificatePanelData,
  CertificateRules,
  CertificateSummary,
  PemeFilters,
  PemeList,
} from '../types.ts'

const BASE = '/api/peme-certificates'
const EXPORT_TIMEOUT_MS = 60_000

type Options = Omit<NonNullable<Parameters<typeof requestJson>[1]>, 'base'>

const named = <T>(answer: Promise<T>) => refusalNamed(answer, 'peme.refused')
const pemeJson = <T>(path: string, options: Options) => named(requestJson<T>(path, { ...options, base: BASE }))

type Paged = { sort: string; page: number; pageSize: number }
export type CertificateListQuery = CertificateFilters & Paged
export type PemeListQuery = PemeFilters & Paged

/** What the page's tabs load. Every page of a list read is logged with the crew members on it. */
export type CertificateServices = {
  list(query: CertificateListQuery, signal?: AbortSignal): Promise<CertificateList>
  /** The tiles and charts. The server keeps them for a minute. */
  summary(signal?: AbortSignal): Promise<CertificateSummary>
  filterOptions(signal?: AbortSignal): Promise<CertificateOptions>
  /** The side panel. Every one opened is logged. */
  crew(crewId: number, signal?: AbortSignal): Promise<CertificatePanelData>
  /** The whole filtered list as a CSV file, logged before it is sent. Refused above 5,000 rows. */
  exportList(filters: CertificateFilters, sort: string): Promise<ExportedFile>
  /** The PEMEs this user may open, with the tiles' counts. */
  requests(query: PemeListQuery, signal?: AbortSignal): Promise<PemeList>
  exportRequests(filters: PemeFilters, sort: string): Promise<ExportedFile>
  rules(signal?: AbortSignal): Promise<CertificateRules>
}

async function pemeFile(path: string, query: (CertificateFilters | PemeFilters) & { sort: string }, name: string): Promise<ExportedFile> {
  const { blob, fileName } = await named(requestFile(path, { query, timeoutMs: EXPORT_TIMEOUT_MS, base: BASE }))
  return { blob, fileName: fileName ?? name }
}

export const apiCertificateServices: CertificateServices = {
  list: (query, signal) => pemeJson<CertificateList>('/certificates', { query, signal }),
  summary: (signal) => pemeJson<CertificateSummary>('/certificates/summary', { signal }),
  filterOptions: (signal) => pemeJson<CertificateOptions>('/filters', { signal }),
  crew: (crewId, signal) => pemeJson<CertificatePanelData>(`/certificates/crew/${crewId}`, { signal }),
  exportList: (filters, sort) => pemeFile('/certificates/export.csv', { ...filters, sort }, 'certificates.csv'),
  requests: (query, signal) => pemeJson<PemeList>('/requests', { query, signal }),
  exportRequests: (filters, sort) => pemeFile('/requests/export.csv', { ...filters, sort }, 'peme.csv'),
  rules: (signal) => pemeJson<CertificateRules>('/rules', { signal }),
}

/** What a request for this certificate starts with (P-3): the crew member and the purpose that gives it, nothing about their record. */
export const loadCertificateRequestStart = (crewId: number, type: string, signal?: AbortSignal) =>
  pemeJson<ApiSchemas['WorkforceRequestStartView']>(`/certificates/crew/${crewId}/request-start`, { query: { type }, signal })
