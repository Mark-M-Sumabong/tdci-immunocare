import type { DeploymentClearancesService } from '../../services/deploymentClearances.ts'
import type { ClearancePageStart } from './clearanceForm.ts'
import type { Clearance, ClearanceReadiness } from './types.ts'

/** `options`: what a draft can be filled in with; null for a clearance that can only be read or decided. */
type Loaded = { options: ClearanceReadiness | null; clearance: Clearance | null; reopened: boolean }

export async function loadClearance(start: ClearancePageStart, service: DeploymentClearancesService, signal?: AbortSignal): Promise<Loaded> {
  if ('id' in start) {
    const clearance = await service.get(start.id, signal)
    return { options: clearance.actions.edit ? await service.readiness(clearance.crew.crewId, signal) : null, clearance, reopened: false }
  }
  const options = await service.readiness(start.crewId, signal)
  // The user's own draft goes on; there can't be a second one.
  const draft = options.open?.mine && options.open.status === 'draft' ? await service.get(options.open.id, signal) : null
  return { options, clearance: draft, reopened: draft !== null }
}
