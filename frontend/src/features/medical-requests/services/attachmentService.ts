import type { AttachmentChange, AttachmentView, ContentDisposition, RequiredDocuments } from '../types/medicalRequest.ts'
import { UPLOAD_TIMEOUT_MS, requestBlob, requestJson, requestNoContent } from './http.ts'

/**
 * The files attached to the signed-in user's own draft (section 13.10). Failures reject with ApiProblem: 'validation'
 * (an upload's `code` and field errors, also for a 413), 'not-found' (the draft or file isn't available) and
 * 'conflict' ('stale-version' of the attachment itself, or 'not-a-draft').
 */
export interface AttachmentService {
  /** The attachments that aren't deleted, oldest first. */
  list(draftId: number, signal?: AbortSignal): Promise<AttachmentView[]>
  /** The package's required document types and which of them have an included attachment. */
  requiredDocuments(draftId: number, signal?: AbortSignal): Promise<RequiredDocuments>
  upload(draftId: number, file: File, documentTypeId: number, includeInRequest: boolean, signal?: AbortSignal): Promise<AttachmentView>
  /** `version` is the attachment's own, from the list. */
  update(draftId: number, attachmentId: number, change: AttachmentChange, version: number, signal?: AbortSignal): Promise<AttachmentView>
  /** Soft-deletes the attachment; also succeeds when it was deleted already. */
  remove(draftId: number, attachmentId: number, signal?: AbortSignal): Promise<void>
  /** The file itself. The API records every call in the access log before it sends anything. */
  content(draftId: number, attachmentId: number, disposition: ContentDisposition, signal?: AbortSignal): Promise<Blob>
}

export const apiAttachmentService: AttachmentService = {
  list: (draftId, signal) => requestJson<AttachmentView[]>(`/drafts/${draftId}/attachments`, { signal }),
  requiredDocuments: (draftId, signal) => requestJson<RequiredDocuments>(`/drafts/${draftId}/required-documents`, { signal }),
  upload: (draftId, file, documentTypeId, includeInRequest, signal) => {
    const form = new FormData()
    form.append('file', file, file.name)
    form.append('documentTypeId', String(documentTypeId))
    form.append('includeInRequest', String(includeInRequest))
    return requestJson<AttachmentView>(`/drafts/${draftId}/attachments`, { method: 'POST', body: form, signal, timeoutMs: UPLOAD_TIMEOUT_MS })
  },
  update: (draftId, attachmentId, change, version, signal) =>
    requestJson<AttachmentView>(`/drafts/${draftId}/attachments/${attachmentId}`, { method: 'PATCH', body: { ...change, version }, signal }),
  remove: (draftId, attachmentId, signal) =>
    requestNoContent(`/drafts/${draftId}/attachments/${attachmentId}`, { method: 'DELETE', signal }),
  content: (draftId, attachmentId, disposition, signal) =>
    requestBlob(`/drafts/${draftId}/attachments/${attachmentId}/content`, { query: { disposition }, signal, timeoutMs: UPLOAD_TIMEOUT_MS }),
}
