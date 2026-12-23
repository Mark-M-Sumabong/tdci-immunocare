import { requestJson } from '../../../../services/http.ts'
import type { Person } from '../types.ts'
import { API_BASE } from './shared.ts'

/** Which thread a mention search is for: an existing one, or a new thread of a sensitivity. */
export type MentionScope = { threadId: number } | { sensitivity: 'Standard' | 'Clinical' }

/**
 * People for the screen's pickers (B5, section 19.1): the users who may be mentioned (PostMessage; names and roles
 * only), and the clinic contacts and crew member a thread can include or a message be recorded from (PostMessage or
 * RecordExternalMessage).
 */
export interface PeopleService {
  mentionable(requestId: number, query: string, scope: MentionScope, signal?: AbortSignal): Promise<Person[]>
  contacts(requestId: number, signal?: AbortSignal): Promise<Person[]>
}

export const apiPeopleService: PeopleService = {
  mentionable: (requestId, query, scope, signal) =>
    requestJson<Person[]>(`/medical-requests/${requestId}/mentionable-users`, {
      base: API_BASE,
      signal,
      query: { q: query, threadId: 'threadId' in scope ? scope.threadId : undefined, sensitivity: 'sensitivity' in scope ? scope.sensitivity : undefined },
    }),
  contacts: (requestId, signal) => requestJson<Person[]>(`/medical-requests/${requestId}/contacts`, { base: API_BASE, signal }),
}
