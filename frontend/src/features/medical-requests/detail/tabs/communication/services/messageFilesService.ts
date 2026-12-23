import { requestBlob, requestJson, UPLOAD_TIMEOUT_MS } from '../../../../services/http.ts'
import type { ContentDisposition } from '../../../../types/requestDetail.ts'
import type { DocumentType, MessageFile } from '../types.ts'
import { API_BASE } from './shared.ts'

/**
 * A message's files (section 19.1): uploaded for the request first (stage `communication`, with a document type the
 * viewer may read), then attached by their uploader to one message. A file is read only through its message, and
 * every read is access-logged. Uploads need PostMessage; reading needs ViewCommunication, and clinical access for a
 * clinical type.
 */
export interface MessageFilesService {
  documentTypes(requestId: number, signal?: AbortSignal): Promise<DocumentType[]>
  upload(requestId: number, file: File, documentTypeId: number): Promise<MessageFile>
  content(messageId: number, attachmentId: number, disposition: ContentDisposition, signal?: AbortSignal): Promise<Blob>
}

export const apiMessageFilesService: MessageFilesService = {
  documentTypes: (requestId, signal) =>
    requestJson<DocumentType[]>(`/medical-requests/${requestId}/message-files/document-types`, { base: API_BASE, signal }),
  upload: (requestId, file, documentTypeId) => {
    const form = new FormData()
    form.append('file', file)
    form.append('documentTypeId', String(documentTypeId))
    return requestJson<MessageFile>(`/medical-requests/${requestId}/message-files`, {
      base: API_BASE,
      method: 'POST',
      body: form,
      timeoutMs: UPLOAD_TIMEOUT_MS,
    })
  },
  content: (messageId, attachmentId, disposition, signal) =>
    requestBlob(`/messages/${messageId}/attachments/${attachmentId}/content`, { base: API_BASE, signal, query: { disposition } }),
}
