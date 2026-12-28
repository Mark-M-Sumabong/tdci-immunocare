import type { StageDocumentUploaded } from '../types/requestDetail.ts'
import { clt } from '../approvals/clarifications/clarificationText.ts'
import { at } from './actions/actionText.ts'
import { dt } from './detailText.ts'

/** What the last dialog did, for the success banner. */
export type Done =
  | { kind: 'approved' | 'rejected' | 'confirmed' | 'checkedIn' | 'progressUpdated' | 'resultsRecorded' | 'resultsCorrected' | 'cancelled' | 'reopenRequested' }
  | { kind: 'clarificationAnswered'; number: string; looksClinical: boolean }
  | { kind: 'uploaded'; document: StageDocumentUploaded }
  | { kind: 'finalized'; team: string }

export function doneText(done: Done, part: 'title' | 'message'): string {
  switch (done.kind) {
    case 'approved':
    case 'rejected':
      return dt(`decision.done.${done.kind}.${part}`)
    case 'cancelled':
      return dt(`cancelRequest.done.${part}`)
    case 'reopenRequested':
      return at(`reopen.done.${part}`)
    case 'clarificationAnswered':
      return part === 'title' ? clt('done.answered', { number: done.number }) : clt(done.looksClinical ? 'done.looksClinical' : 'banner.answeredText')
    case 'uploaded':
      return dt(`scheduling.done.uploaded.${part}`, { name: done.document.fileName })
    case 'finalized':
      return dt(`scheduling.done.finalized.${part}`, { team: done.team })
    default:
      return dt(`scheduling.done.${done.kind}.${part}`)
  }
}
