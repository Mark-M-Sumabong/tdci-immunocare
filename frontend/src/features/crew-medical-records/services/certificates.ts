import type { RecordDraft } from '../create/types.ts'
import { UPLOAD_TIMEOUT_MS } from '../../medical-requests/services/http.ts'
import { recordsJson } from './recordsHttp.ts'

/** The certificate form, as the API takes it: whole, with '' for what is empty. */
export type CertificateInput = {
  typeCode: string
  issuer: string
  number: string
  issuedOn: string
  /** '' lets the server work it out from the validity rules. */
  expiresOn: string
  outcome: string
  replacesCertificateId: number | null
  /** A new file; null keeps the one there is, unless `removeFile`. */
  file: File | null
  removeFile: boolean
}

/** The certificates of a draft (section 4). Each change answers the whole draft. */
export interface CertificatesService {
  add(draftId: number, input: CertificateInput): Promise<RecordDraft>
  /** `version` is the certificate's own. */
  change(draftId: number, certificateId: number, version: number, input: CertificateInput): Promise<RecordDraft>
  remove(draftId: number, certificateId: number): Promise<RecordDraft>
}

function formOf(input: CertificateInput, version?: number): FormData {
  const form = new FormData()
  const { file, removeFile, replacesCertificateId, ...fields } = input
  for (const [name, value] of Object.entries(fields)) {
    if (value.trim()) form.set(name, value.trim())
  }
  if (replacesCertificateId !== null) form.set('replacesCertificateId', String(replacesCertificateId))
  if (file) form.set('file', file)
  else if (removeFile) form.set('removeFile', 'true')
  if (version !== undefined) form.set('version', String(version))
  return form
}

export const apiCertificatesService: CertificatesService = {
  add: (draftId, input) => recordsJson<RecordDraft>(`/drafts/${draftId}/certificates`, { method: 'POST', body: formOf(input), timeoutMs: UPLOAD_TIMEOUT_MS }),
  change: (draftId, certificateId, version, input) =>
    recordsJson<RecordDraft>(`/drafts/${draftId}/certificates/${certificateId}`, { method: 'PATCH', body: formOf(input, version), timeoutMs: UPLOAD_TIMEOUT_MS }),
  remove: (draftId, certificateId) => recordsJson<RecordDraft>(`/drafts/${draftId}/certificates/${certificateId}`, { method: 'DELETE' }),
}
