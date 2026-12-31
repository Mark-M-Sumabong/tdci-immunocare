import type { MedicalSummary, SummaryGenerated, SummaryPreview, SummaryRecipient, SummaryValues } from '../actions/medicalSummary/types.ts'
import type { ExportedFile } from './recordsExport.ts'
import { recordsFile, recordsJson } from './recordsHttp.ts'

const FILE_TIMEOUT_MS = 60_000

/** Medical summaries (E4). A saved one never changes; every read, download and share is logged. */
export interface SummariesService {
  /** Without a period: the last 12 months. The answer has everything the viewer may read, and what the setup can offer. */
  preview(crewId: number, period: { from: string; to: string } | null, signal?: AbortSignal): Promise<SummaryPreview>
  /** `key` is the attempt's: a retry after no answer never makes a second summary. */
  generate(crewId: number, values: SummaryValues, key: string): Promise<SummaryGenerated>
  get(id: number, signal?: AbortSignal): Promise<MedicalSummary>
  pdf(id: number, number: string): Promise<ExportedFile>
  recipients(id: number, signal?: AbortSignal): Promise<SummaryRecipient[]>
  /** Answers how many didn't have it yet. */
  share(id: number, userIds: readonly number[]): Promise<number>
}

export const apiSummariesService: SummariesService = {
  preview: (crewId, period, signal) => recordsJson<SummaryPreview>(`/${crewId}/summaries/preview`, { method: 'POST', body: { ...period }, signal }),
  generate: (crewId, values, key) =>
    recordsJson<SummaryGenerated>(`/${crewId}/summaries`, { method: 'POST', body: values, headers: { 'Idempotency-Key': key }, timeoutMs: FILE_TIMEOUT_MS }),
  get: (id, signal) => recordsJson<MedicalSummary>(`/summaries/${id}`, { signal }),
  pdf: async (id, number) => {
    const { blob, fileName } = await recordsFile(`/summaries/${id}.pdf`, { timeoutMs: FILE_TIMEOUT_MS })
    return { blob, fileName: fileName ?? `${number}.pdf` }
  },
  recipients: async (id, signal) => (await recordsJson<{ users: SummaryRecipient[] }>(`/summaries/${id}/share-options`, { signal })).users,
  share: async (id, userIds) => (await recordsJson<{ shared: number }>(`/summaries/${id}/share`, { method: 'POST', body: { userIds } })).shared,
}
