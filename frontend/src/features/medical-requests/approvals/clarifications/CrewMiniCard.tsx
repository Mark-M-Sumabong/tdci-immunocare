import type { ReactNode } from 'react'
import { InitialsAvatar } from '../../../../components/layout/EntitySummaryStrip.tsx'
import { crewInitials } from '../../tracking/hub/hubQuery.ts'
import type { ApprovalItem } from '../types.ts'
import { clt } from './clarificationText.ts'

export type ClarifiedRequest = Pick<ApprovalItem, 'requestId' | 'requestNumber' | 'crew' | 'serviceType' | 'vesselName'>

/** Who and what a clarification is about: crew member, service, deployment and request number, with the status beside them. */
export function CrewMiniCard({ request, badge }: { request: ClarifiedRequest; badge: ReactNode }) {
  const { crew } = request
  return (
    <section className="hub__preview-crew clarification-crew" aria-label={crew.name}>
      <InitialsAvatar initials={crewInitials(crew.name)} size={44} />
      <div className="hub__stack">
        <span className="hub__strong">{crew.name}</span>
        <span className="hub__muted">{clt('send.crewId', { code: crew.code })}</span>
        <span className="hub__muted">{[request.serviceType.name, request.vesselName, request.requestNumber].filter(Boolean).join(' · ')}</span>
      </div>
      <div className="clarification-crew__badge">{badge}</div>
    </section>
  )
}
