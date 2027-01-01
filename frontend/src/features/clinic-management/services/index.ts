import { requestFile, requestJson } from '../../medical-requests/services/http.ts'
import { refusalNamed, type ExportedFile } from '../../workforce-readiness/services/index.ts'
import type { ClinicChange, ClinicDetail, ClinicFilters, ClinicList, ClinicOptions, ClinicTilesData, NewClinic } from '../types.ts'

const BASE = '/api/clinics'
const EXPORT_TIMEOUT_MS = 60_000

type Options = Omit<NonNullable<Parameters<typeof requestJson>[1]>, 'base'>

const named = <T>(answer: Promise<T>) => refusalNamed(answer, 'clinics.refused')
const clinicsJson = <T>(path: string, options: Options) => named(requestJson<T>(path, { ...options, base: BASE }))

export type ClinicListQuery = ClinicFilters & { sort: string; page: number; pageSize: number }

export type ClinicServices = {
  list(query: ClinicListQuery, signal?: AbortSignal): Promise<ClinicList>
  /** The tiles. The server keeps them for a minute. */
  summary(signal?: AbortSignal): Promise<ClinicTilesData>
  filterOptions(signal?: AbortSignal): Promise<ClinicOptions>
  /** One clinic. Every one opened is logged. */
  clinic(clinicId: number, signal?: AbortSignal): Promise<ClinicDetail>
  /** The whole filtered list as a CSV file, logged before it is sent. Refused above 5,000 rows. */
  exportList(filters: ClinicFilters, sort: string): Promise<ExportedFile>
  /** The same key never adds a clinic twice. */
  create(input: NewClinic, idempotencyKey: string): Promise<ClinicChange>
}

export const apiClinicServices: ClinicServices = {
  list: (query, signal) => clinicsJson<ClinicList>('', { query, signal }),
  summary: (signal) => clinicsJson<ClinicTilesData>('/summary', { signal }),
  filterOptions: (signal) => clinicsJson<ClinicOptions>('/filters', { signal }),
  clinic: (clinicId, signal) => clinicsJson<ClinicDetail>(`/${clinicId}`, { signal }),
  exportList: async (filters, sort) => {
    const { blob, fileName } = await named(requestFile('/export.csv', { query: { ...filters, sort }, timeoutMs: EXPORT_TIMEOUT_MS, base: BASE }))
    return { blob, fileName: fileName ?? 'clinics.csv' }
  },
  create: (input, idempotencyKey) => clinicsJson<ClinicChange>('', { method: 'POST', body: input, headers: { 'Idempotency-Key': idempotencyKey } }),
}
