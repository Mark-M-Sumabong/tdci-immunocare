import type { Clearance, ClearanceApprovals, ClearanceReadiness, ClearanceReasons, ClearanceValues, Verification } from '../actions/deploymentClearance/types.ts'
import type { ExportedFile } from './recordsExport.ts'
import { recordsFile, recordsJson } from './recordsHttp.ts'

const FILE_TIMEOUT_MS = 60_000

/** Deployment clearances (E6). Its state and version guard every change, so sending one twice does it once. */
export interface DeploymentClearancesService {
  readiness(crewId: number, signal?: AbortSignal): Promise<ClearanceReadiness>
  /** Answers the user's own draft for this crew member when there is one, unchanged. */
  start(crewId: number, values: ClearanceValues): Promise<Clearance>
  get(id: number, signal?: AbortSignal): Promise<Clearance>
  save(id: number, values: ClearanceValues): Promise<Clearance>
  submit(id: number, version: number): Promise<Clearance>
  withdraw(id: number, version: number): Promise<Clearance>
  approve(id: number, version: number, note: string | null): Promise<Clearance>
  reject(id: number, version: number, reasonCode: string, note: string | null): Promise<Clearance>
  /** Gives it its number, code and document. */
  issue(id: number, version: number): Promise<Clearance>
  revoke(id: number, version: number, reasonCode: string, note: string | null): Promise<Clearance>
  /** Answers how many people were told. */
  notify(id: number): Promise<number>
  pdf(id: number, number: string): Promise<ExportedFile>
  approvals(view: 'pending' | 'decided', signal?: AbortSignal): Promise<ClearanceApprovals>
  reasons(signal?: AbortSignal): Promise<ClearanceReasons>
  verify(number: string, code: string): Promise<Verification>
  /** For a notice's reader, who has no code. */
  verification(id: number, signal?: AbortSignal): Promise<Verification>
}

const BASE = '/deployment-clearances'
const post = <T>(id: number, action: string, body: unknown, timeoutMs?: number) => recordsJson<T>(`${BASE}/${id}/${action}`, { method: 'POST', body, ...(timeoutMs ? { timeoutMs } : {}) })

export const apiDeploymentClearancesService: DeploymentClearancesService = {
  readiness: (crewId, signal) => recordsJson<ClearanceReadiness>(`/${crewId}/clearance-readiness`, { signal }),
  start: (crewId, values) => recordsJson<Clearance>(`/${crewId}${BASE}`, { method: 'POST', body: values }),
  get: (id, signal) => recordsJson<Clearance>(`${BASE}/${id}`, { signal }),
  save: (id, values) => recordsJson<Clearance>(`${BASE}/${id}`, { method: 'PATCH', body: values }),
  submit: (id, version) => post<Clearance>(id, 'submit', { version }),
  withdraw: (id, version) => post<Clearance>(id, 'withdraw', { version }),
  approve: (id, version, note) => post<Clearance>(id, 'approve', { version, note }),
  reject: (id, version, reasonCode, note) => post<Clearance>(id, 'reject', { version, reasonCode, note }),
  issue: (id, version) => post<Clearance>(id, 'issue', { version }, FILE_TIMEOUT_MS),
  revoke: (id, version, reasonCode, note) => post<Clearance>(id, 'revoke', { version, reasonCode, note }),
  notify: async (id) => (await post<{ notified: number }>(id, 'notify', {})).notified,
  pdf: async (id, number) => {
    const { blob, fileName } = await recordsFile(`${BASE}/${id}.pdf`, { timeoutMs: FILE_TIMEOUT_MS })
    return { blob, fileName: fileName ?? `${number}.pdf` }
  },
  approvals: (view, signal) => recordsJson<ClearanceApprovals>(`${BASE}/approvals`, { query: { view }, signal }),
  reasons: (signal) => recordsJson<ClearanceReasons>(`${BASE}/reasons`, { signal }),
  verify: (number, code) => recordsJson<Verification>('/verify', { method: 'POST', body: { number, code } }),
  verification: (id, signal) => recordsJson<Verification>(`${BASE}/${id}/verification`, { signal }),
}
