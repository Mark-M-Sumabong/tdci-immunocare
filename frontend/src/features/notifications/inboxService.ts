import { requestJson } from '../medical-requests/services/http.ts'
import type { Inbox } from './inbox.ts'

const BASE = '/api/me/notifications/inbox'

/** The signed-in user's notices across every request (`/api/me/notifications/inbox`). Marking answers the new unread count. */
export interface InboxService {
  read(before: number | null, signal?: AbortSignal): Promise<Inbox>
  markRead(which: { id: number } | { upTo: number }): Promise<number>
}

export const apiInboxService: InboxService = {
  read: (before, signal) => requestJson<Inbox>('', { base: BASE, query: { before }, signal }),
  markRead: async (which) =>
    (await requestJson<{ unread: number }>('/read', { base: BASE, method: 'POST', body: 'id' in which ? { ids: [which.id] } : { upTo: which.upTo } })).unread,
}
