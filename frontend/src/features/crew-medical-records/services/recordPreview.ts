import type { MedicalSummary, RecordFile, RecordPreview, RecordPreviewTab } from '../types.ts'
import { recordsBlob, recordsJson } from './recordsHttp.ts'

/** Which file: one uploaded to the record, or a certificate's. */
export type RecordFileRef = Pick<RecordFile, 'source' | 'id'>

/** One crew member. Every read is logged; a file's before it is sent. */
export interface RecordPreviewService {
  get(crewId: number, tab: RecordPreviewTab, signal?: AbortSignal): Promise<RecordPreview>
  /** Needs clinical access. */
  file(crewId: number, file: RecordFileRef, disposition: 'inline' | 'attachment', signal?: AbortSignal): Promise<Blob>
  summary(crewId: number): Promise<MedicalSummary>
}

const FILE_TIMEOUT_MS = 60_000

export const apiRecordPreviewService: RecordPreviewService = {
  get: (crewId, tab, signal) => recordsJson<RecordPreview>(`/${crewId}/preview`, { query: { tab }, signal }),
  file: (crewId, file, disposition, signal) =>
    recordsBlob(`/${crewId}/${file.source === 'Record' ? 'files' : 'certificates'}/${file.id}/content`, {
      query: { disposition },
      signal,
      timeoutMs: FILE_TIMEOUT_MS,
    }),
  summary: (crewId) => recordsJson<MedicalSummary>(`/${crewId}/summary`),
}
