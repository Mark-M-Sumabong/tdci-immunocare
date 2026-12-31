import type { DraftService } from '../services/draftService.ts'
import { ApiProblem, describeProblem } from '../services/http.ts'

export type DiscardResult = { kind: 'gone' } | { kind: 'submitted'; id: number } | { kind: 'failed'; message: string }

/** Deletes the draft. One that is gone already counts as done; one submitted in another tab is never deleted. */
export async function discardDraft(drafts: Pick<DraftService, 'discard'>, id: number): Promise<DiscardResult> {
  try {
    await drafts.discard(id)
    return { kind: 'gone' }
  } catch (error) {
    if (error instanceof ApiProblem && error.kind === 'not-found') {
      return { kind: 'gone' }
    }
    if (error instanceof ApiProblem && error.conflictCode === 'not-a-draft') {
      return { kind: 'submitted', id }
    }
    return { kind: 'failed', message: describeProblem(error) }
  }
}
