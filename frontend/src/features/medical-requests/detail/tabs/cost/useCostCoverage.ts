import { useLoad, type Loaded } from '../../useRequestDetail.ts'
import { apiCostService, type CostService } from './services/costService.ts'
import type { CostTabData } from './types.ts'

/**
 * The Cost & Coverage tab, loaded only while it is the open tab: when opened, and after an action on the page changed
 * the request (the page calls `refresh`, e.g. after Approve or Reschedule took a new estimate). Unlike Process Tracking
 * and SLA, it doesn't reload when the user comes back to the window: costs change only through those actions, and
 * every load is an access-log entry (Q-M3-1).
 */
export function useCostCoverage(id: number, enabled: boolean, service: CostService = apiCostService): Loaded<CostTabData> {
  return useLoad<CostTabData>(`cost:${id}`, enabled, (signal) => service.get(id, signal))
}
