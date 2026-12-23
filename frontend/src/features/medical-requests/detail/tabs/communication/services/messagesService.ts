import { requestJson } from '../../../../services/http.ts'
import { MESSAGES_PAGE_SIZE, type CommunicationChange, type MessagesPage, type PostMessageInput } from '../types.ts'
import { API_BASE } from './shared.ts'

/** Which messages a read asks for: the newest page, a page `before` a message (older), or every message `after` one (the poll, B7). */
export type MessagesQuery = { before?: number; after?: number }

/**
 * A thread's messages (section 19.1): reads need ViewCommunication (404 without it, or for a Clinical thread without
 * clinical access: it is absent). Posting needs PostMessage, and RecordExternalMessage for a recorded message. Edit and
 * retract need the version; an edit after 15 minutes answers 409. Marking read is idempotent.
 */
export interface MessagesService {
  list(threadId: number, query: MessagesQuery, signal?: AbortSignal): Promise<MessagesPage>
  post(threadId: number, input: PostMessageInput, idempotencyKey: string): Promise<CommunicationChange>
  edit(messageId: number, body: string, version: number): Promise<CommunicationChange>
  retract(messageId: number, version: number): Promise<CommunicationChange>
  markRead(threadId: number, lastMessageId: number): Promise<void>
}

export const apiMessagesService: MessagesService = {
  list: (threadId, query, signal) =>
    requestJson<MessagesPage>(`/threads/${threadId}/messages`, {
      base: API_BASE,
      signal,
      query: { before: query.before, after: query.after, pageSize: MESSAGES_PAGE_SIZE },
    }),
  post: (threadId, input, idempotencyKey) =>
    requestJson<CommunicationChange>(`/threads/${threadId}/messages`, {
      base: API_BASE,
      method: 'POST',
      body: input,
      headers: { 'Idempotency-Key': idempotencyKey },
    }),
  edit: (messageId, body, version) =>
    requestJson<CommunicationChange>(`/messages/${messageId}`, { base: API_BASE, method: 'PATCH', body: { body, version } }),
  retract: (messageId, version) =>
    requestJson<CommunicationChange>(`/messages/${messageId}/retract`, { base: API_BASE, method: 'POST', body: { version } }),
  markRead: async (threadId, lastMessageId) => {
    await requestJson<unknown>(`/threads/${threadId}/read`, { base: API_BASE, method: 'POST', body: { lastMessageId } })
  },
}
