import { requestJson } from '../../../../services/http.ts'
import type { CommunicationChange, NoteItemInput, NoteItemsData, UpdateNoteItemInput } from '../types.ts'
import { API_BASE } from './shared.ts'

/**
 * Notes, actions and decisions (section 19.1): reading needs ViewCommunication; creating and changing them need
 * ManageNoteItems (403 without it). Items made from a message in a hidden Clinical thread are absent.
 */
export interface NoteItemsService {
  list(requestId: number, signal?: AbortSignal): Promise<NoteItemsData>
  create(requestId: number, input: NoteItemInput, idempotencyKey: string): Promise<CommunicationChange>
  update(itemId: number, input: UpdateNoteItemInput): Promise<CommunicationChange>
}

export const apiNoteItemsService: NoteItemsService = {
  list: (requestId, signal) => requestJson<NoteItemsData>(`/medical-requests/${requestId}/note-items`, { base: API_BASE, signal }),
  create: (requestId, input, idempotencyKey) =>
    requestJson<CommunicationChange>(`/medical-requests/${requestId}/note-items`, {
      base: API_BASE,
      method: 'POST',
      body: input,
      headers: { 'Idempotency-Key': idempotencyKey },
    }),
  update: (itemId, input) => requestJson<CommunicationChange>(`/note-items/${itemId}`, { base: API_BASE, method: 'PATCH', body: input }),
}
