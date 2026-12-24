import { ArrowRight } from 'lucide-react'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { appPaths, navigate, type RequestOrigin } from '../../../../routes/appRoute.ts'
import { pageOfKind } from './actionPages.ts'
import { at } from './actionText.ts'
import type { ChangeRequestKind } from './types.ts'

/** On the request page: a change waits for approval, with the way to its page for its author and its approvers. */
export function PendingChangeCallout({ requestId, kind, from }: { requestId: number; kind: ChangeRequestKind; from: RequestOrigin | null }) {
  const page = pageOfKind(kind)
  return (
    <div className="print-hidden pending-change">
      <InfoCallout title={at('banner.status.PendingApproval', { kind: at(`kinds.${kind}`) })}>
        <p>{at('pendingChange.text')}</p>
        {page ? (
          <button type="button" className="button button--small" onClick={() => navigate(appPaths.requestAction(requestId, page, from))}>
            {at('pendingChange.open')}
            <ArrowRight size={14} aria-hidden="true" />
          </button>
        ) : null}
      </InfoCallout>
    </div>
  )
}
