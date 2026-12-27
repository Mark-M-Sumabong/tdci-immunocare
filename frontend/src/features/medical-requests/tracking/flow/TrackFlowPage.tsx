import type { AppRoute } from '../../../../routes/appRoute.ts'
import { apiTrackingServices, type TrackingServices } from '../services/index.ts'
import { SearchRequestStep } from './step1-search/SearchRequestStep.tsx'
import { TrackedRequest } from './TrackedRequest.tsx'

type TrackFlowPageProps = {
  route: Extract<AppRoute, { kind: 'track' | 'track-request' }>
  services?: TrackingServices
}

/** `/medical-requests/track` and what is under it: Track Another Request (docs/architecture/medical-request-tracking.md, Part C). */
export function TrackFlowPage({ route, services = apiTrackingServices }: TrackFlowPageProps) {
  return route.kind === 'track' ? (
    <SearchRequestStep services={services} />
  ) : (
    // Keyed by the request only: its steps share one load, which counts as one view.
    <TrackedRequest key={route.id} id={route.id} step={route.step} part={route.part} services={services} />
  )
}
