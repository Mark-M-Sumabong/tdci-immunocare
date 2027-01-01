import { requestFile, requestJson } from '../../medical-requests/services/http.ts'
import { refusalNamed, type ExportedFile } from '../../workforce-readiness/services/index.ts'
import type { ApiSchemas } from '../../../api/apiTypes.ts'
import type {
  ClinicAppointments,
  ClinicCalendar,
  ClinicChange,
  ClinicContracts,
  ClinicDetail,
  ClinicFilters,
  ClinicImpact,
  ClinicImpactInput,
  ClinicList,
  ClinicOptions,
  ClinicPrices,
  ClinicTilesData,
  NewClinic,
} from '../types.ts'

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
  /** How full each day of a month ("2027-01") is. */
  calendar(clinicId: number, month: string, signal?: AbortSignal): Promise<ClinicCalendar>
  /** The appointments to come that the user may open. Every page that names somebody is logged. */
  appointments(clinicId: number, query: { affected: boolean; page: number; pageSize: number }, signal?: AbortSignal): Promise<ClinicAppointments>
  /** What a change would do. Saves nothing. */
  impact(clinicId: number, input: ClinicImpactInput, signal?: AbortSignal): Promise<ClinicImpact>
  // Every change carries the version the user was looking at, and is refused when the clinic has changed since.
  setDetails(clinicId: number, input: ApiSchemas['ClinicDetailsInput']): Promise<ClinicChange>
  setStatus(clinicId: number, input: ApiSchemas['ClinicStatusInput']): Promise<ClinicChange>
  setAccreditations(clinicId: number, input: ApiSchemas['ClinicAccreditationsInput']): Promise<ClinicChange>
  setServices(clinicId: number, input: ApiSchemas['ClinicServicesInput']): Promise<ClinicChange>
  setSchedule(clinicId: number, input: ApiSchemas['ClinicWeekInput']): Promise<ClinicChange>
  addClosure(clinicId: number, input: ApiSchemas['ClinicClosureInput'], idempotencyKey: string): Promise<ClinicChange>
  removeClosure(clinicId: number, closureId: number, version: number): Promise<ClinicChange>
  addContact(clinicId: number, input: ApiSchemas['ClinicPersonInput'], idempotencyKey: string): Promise<ClinicChange>
  setContact(clinicId: number, contactId: number, input: ApiSchemas['ClinicPersonInput']): Promise<ClinicChange>
  /** Needs the right to see costs, like every change of a price. `itemId` is any version's. */
  prices(clinicId: number, signal?: AbortSignal): Promise<ClinicPrices>
  addPrice(clinicId: number, input: ApiSchemas['NewClinicPriceInput'], idempotencyKey: string): Promise<ClinicChange>
  changePrice(clinicId: number, itemId: number, input: ApiSchemas['ClinicPriceVersionInput'], idempotencyKey: string): Promise<ClinicChange>
  endPrice(clinicId: number, itemId: number, input: ApiSchemas['ClinicPriceEndInput']): Promise<ClinicChange>
  withdrawPrice(clinicId: number, itemId: number, input: ApiSchemas['ClinicVersionInput']): Promise<ClinicChange>
  contracts(clinicId: number, signal?: AbortSignal): Promise<ClinicContracts>
  addContract(clinicId: number, input: ApiSchemas['NewClinicContractInput'], idempotencyKey: string): Promise<ClinicChange>
  endContract(clinicId: number, contractId: number, input: ApiSchemas['ClinicContractEndInput']): Promise<ClinicChange>
}

const change = (method: 'POST' | 'PUT' | 'PATCH', path: string, body: unknown, idempotencyKey?: string) =>
  clinicsJson<ClinicChange>(path, { method, body, headers: idempotencyKey ? { 'Idempotency-Key': idempotencyKey } : undefined })

export const apiClinicServices: ClinicServices = {
  list: (query, signal) => clinicsJson<ClinicList>('', { query, signal }),
  summary: (signal) => clinicsJson<ClinicTilesData>('/summary', { signal }),
  filterOptions: (signal) => clinicsJson<ClinicOptions>('/filters', { signal }),
  clinic: (clinicId, signal) => clinicsJson<ClinicDetail>(`/${clinicId}`, { signal }),
  exportList: async (filters, sort) => {
    const { blob, fileName } = await named(requestFile('/export.csv', { query: { ...filters, sort }, timeoutMs: EXPORT_TIMEOUT_MS, base: BASE }))
    return { blob, fileName: fileName ?? 'clinics.csv' }
  },
  create: (input, idempotencyKey) => change('POST', '', input, idempotencyKey),
  calendar: (clinicId, month, signal) => clinicsJson<ClinicCalendar>(`/${clinicId}/calendar`, { query: { month }, signal }),
  appointments: (clinicId, { affected, ...paging }, signal) =>
    clinicsJson<ClinicAppointments>(`/${clinicId}/appointments`, { query: { ...paging, affected: affected ? 'true' : undefined }, signal }),
  impact: (clinicId, input, signal) => clinicsJson<ClinicImpact>(`/${clinicId}/impact`, { method: 'POST', body: input, signal }),
  setDetails: (clinicId, input) => change('PATCH', `/${clinicId}`, input),
  setStatus: (clinicId, input) => change('PUT', `/${clinicId}/status`, input),
  setAccreditations: (clinicId, input) => change('PUT', `/${clinicId}/accreditations`, input),
  setServices: (clinicId, input) => change('PUT', `/${clinicId}/services`, input),
  setSchedule: (clinicId, input) => change('PUT', `/${clinicId}/schedule`, input),
  addClosure: (clinicId, input, idempotencyKey) => change('POST', `/${clinicId}/closures`, input, idempotencyKey),
  removeClosure: (clinicId, closureId, version) => clinicsJson<ClinicChange>(`/${clinicId}/closures/${closureId}`, { method: 'DELETE', query: { version } }),
  addContact: (clinicId, input, idempotencyKey) => change('POST', `/${clinicId}/contacts`, input, idempotencyKey),
  setContact: (clinicId, contactId, input) => change('PATCH', `/${clinicId}/contacts/${contactId}`, input),
  prices: (clinicId, signal) => clinicsJson<ClinicPrices>(`/${clinicId}/prices`, { signal }),
  addPrice: (clinicId, input, idempotencyKey) => change('POST', `/${clinicId}/prices`, input, idempotencyKey),
  changePrice: (clinicId, itemId, input, idempotencyKey) => change('POST', `/${clinicId}/prices/${itemId}/versions`, input, idempotencyKey),
  endPrice: (clinicId, itemId, input) => change('POST', `/${clinicId}/prices/${itemId}/end`, input),
  withdrawPrice: (clinicId, itemId, input) => change('POST', `/${clinicId}/prices/${itemId}/withdraw`, input),
  contracts: (clinicId, signal) => clinicsJson<ClinicContracts>(`/${clinicId}/contracts`, { signal }),
  addContract: (clinicId, input, idempotencyKey) => change('POST', `/${clinicId}/contracts`, input, idempotencyKey),
  endContract: (clinicId, contractId, input) => change('POST', `/${clinicId}/contracts/${contractId}/end`, input),
}
