import { useLoad } from '../useRequestDetail.ts'
import { currentChangeRequest } from './actionText.ts'
import type { ChangeReasonSet, ChangeRequestService } from './changeRequestService.ts'
import type { ChangeReason, ChangeRequest, ChangeRequestKind } from './types.ts'

/** The request's change request of one kind that the page shows: the open one, else the last finished one, else null. */
export function useChangeRequest(requestId: number, kind: ChangeRequestKind, enabled: boolean, service: ChangeRequestService) {
  return useLoad<ChangeRequest | null>(`change-request:${requestId}:${kind}`, enabled, async (signal) => {
    const current = currentChangeRequest((await service.list(requestId, kind, signal)).items)
    return current ? service.get(current.id, signal) : null
  })
}

/** The names of a kind's reasons, for a submitted change. */
export function useChangeReasons(set: Exclude<ChangeReasonSet, 'rejection'>, enabled: boolean, service: ChangeRequestService) {
  return useLoad<ChangeReason[]>(`change-reasons:${set}`, enabled, async (signal) => (await service.reasons(set, signal)).items)
}

/** The rejection reasons, loaded once there is an approval to show. */
export function useRejectionReasons(enabled: boolean, service: ChangeRequestService) {
  return useLoad<ChangeReason[]>('rejection-reasons', enabled, async (signal) => (await service.reasons('rejection', signal)).items)
}
