import { ArrowRight } from 'lucide-react'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { appPaths, navigate, type RequestOrigin } from '../../../../routes/appRoute.ts'
import { pageOfKind } from './actionPages.ts'
import { at } from './actionText.ts'
import type { ChangeRequestKind } from './types.ts'

type PendingChangeCalloutProps = {
  requestId: number
  kind: ChangeRequestKind
  /** An open escalation's level. */
  level?: number
  from: RequestOrigin | null
}

/**
 * On the request page: a change waits for approval, or an escalation is open, with the way to its page for its author
 * and for whoever has to act on it.
 */
export function PendingChangeCallout({ requestId, kind, level, from }: PendingChangeCalloutProps) {
  const page = pageOfKind(kind)
  const escalation = kind === 'Escalation'
  return (
    <div className="print-hidden pending-change">
      <InfoCallout
        tone={escalation ? 'warning' : 'info'}
        title={escalation ? at('pendingChange.escalated', { level }) : at('banner.status.PendingApproval', { kind: at(`kinds.${kind}`) })}
      >
        <p>{at(escalation ? 'pendingChange.escalatedText' : 'pendingChange.text')}</p>
        {page ? (
          <button type="button" className="button button--small" onClick={() => navigate(appPaths.requestAction(requestId, page, from))}>
            {at(escalation ? 'pendingChange.openEscalation' : 'pendingChange.open')}
            <ArrowRight size={14} aria-hidden="true" />
          </button>
        ) : null}
      </InfoCallout>
    </div>
  )
}
