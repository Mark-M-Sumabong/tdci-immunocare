import { requestJson } from '../../services/http.ts'
import type { AssignableUsers, AssignInput, CrewReminderInput, LinkType, TrackingChange } from '../types.ts'

/** Step 4's own commands (decisions 2 and 8). Each takes the attempt's key, so a retry after no answer never does it twice. */
export interface TrackingCommandService {
  /** The people the request can be assigned to, by name. The API answers one page: a longer name finds the others. */
  assignableUsers(id: number, text: string, signal?: AbortSignal): Promise<AssignableUsers>
  assign(id: number, input: AssignInput, key: string): Promise<TrackingChange>
  remindCrew(id: number, input: CrewReminderInput, key: string): Promise<TrackingChange>
  link(id: number, input: { requestId: number; type: LinkType }, key: string): Promise<TrackingChange>
  /** Removes the link on both requests. */
  unlink(id: number, linkId: number, key: string): Promise<TrackingChange>
}

const send = (method: 'POST' | 'PUT' | 'DELETE', path: string, key: string, body?: unknown) =>
  requestJson<TrackingChange>(path, { method, body, headers: { 'Idempotency-Key': key } })

export const apiTrackingCommandService: TrackingCommandService = {
  assignableUsers: (id, text, signal) => requestJson<AssignableUsers>(`/${id}/assignable-users`, { query: { q: text }, signal }),
  assign: (id, input, key) => send('PUT', `/${id}/assignee`, key, input),
  remindCrew: (id, input, key) => send('POST', `/${id}/reminders/crew`, key, input),
  link: (id, input, key) => send('POST', `/${id}/links`, key, input),
  unlink: (id, linkId, key) => send('DELETE', `/${id}/links/${linkId}`, key),
}
