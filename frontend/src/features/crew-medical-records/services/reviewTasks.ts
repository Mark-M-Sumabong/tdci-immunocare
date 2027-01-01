import type { ComplianceScope, Person, ReviewTaskList } from '../compliance/types.ts'
import { recordsJson } from './recordsHttp.ts'

export type ReviewInput = { dueOn: string; reviewerIds: number[]; notes: string | null; scope: ComplianceScope }

/** Scheduled compliance reviews (H3). */
export interface ReviewTasksService {
  list(signal?: AbortSignal): Promise<ReviewTaskList>
  /** Everyone who can open the report. */
  reviewers(signal?: AbortSignal): Promise<Person[]>
  /** `key` is the attempt's: a retry after no answer never plans it twice. */
  schedule(input: ReviewInput, key: string): Promise<void>
  close(id: number, how: 'complete' | 'cancel', version: number): Promise<void>
}

export const apiReviewTasksService: ReviewTasksService = {
  list: (signal) => recordsJson<ReviewTaskList>('/review-tasks', { query: { type: 'compliance' }, signal }),
  reviewers: async (signal) => (await recordsJson<{ users: Person[] }>('/review-tasks/options', { signal })).users,
  schedule: async (input, key) => {
    await recordsJson('/review-tasks', { method: 'POST', body: { type: 'compliance', ...input }, headers: { 'Idempotency-Key': key } })
  },
  close: async (id, how, version) => {
    await recordsJson(`/review-tasks/${id}/${how}`, { method: 'POST', body: { version } })
  },
}
