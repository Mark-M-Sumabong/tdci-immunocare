import { useState } from 'react'
import { hasPermission, Permission } from '../../../auth/permissions.ts'
import { useSession } from '../../../auth/sessionContext.ts'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { Panel } from '../../../components/Panel.tsx'
import type { RequestOrigin } from '../../../routes/appRoute.ts'
import '../approvals/clarifications/clarifications.css'
import { ClarificationConversation } from '../approvals/clarifications/ClarificationConversation.tsx'
import { clt } from '../approvals/clarifications/clarificationText.ts'
import { RespondToClarificationDialog } from '../approvals/clarifications/RespondToClarificationDialog.tsx'
import { useThreadMessages } from '../approvals/clarifications/useThreadMessages.ts'
import { apiClarificationServices, type ClarificationServices } from '../approvals/services/index.ts'
import type { ClarificationRound, ClarificationSaved } from '../approvals/types.ts'
import '../tracking/hub/TeamRequestsHubPage.css'
import { useKept } from '../tracking/hub/useKept.ts'
import { ClarificationBanner } from './ClarificationBanner.tsx'
import { useMessageFileViewer } from './tabs/communication/messages/useMessageFileViewer.tsx'

type RequestClarificationProps = {
  requestId: number
  requestNumber: string
  /** The request's own: when it changes, the rounds are read again. */
  version: number
  /** `banner`: over the request page. `beside`: next to the Edit form, with the conversation. */
  place: 'banner' | 'beside'
  from?: RequestOrigin | null
  canRevise?: boolean
  /** The Edit form holds changes that aren't saved: answering now would leave them out. */
  unsaved?: boolean
  onAnswered: (saved: ClarificationSaved) => void
  onChanged: () => void
  services?: ClarificationServices
}

/** The request's clarification for whoever may read its conversation, and the dialog that answers it. Shown only while the request waits for approval. */
export function RequestClarification(props: RequestClarificationProps) {
  const { user } = useSession()
  return hasPermission(user.permissions, Permission.MedicalRequestsViewCommunication) ? <Clarification {...props} /> : null
}

function Clarification({
  requestId,
  requestNumber,
  version,
  place,
  from = null,
  canRevise = false,
  unsaved = false,
  onAnswered,
  onChanged,
  services = apiClarificationServices,
}: RequestClarificationProps) {
  const [round, setRound] = useState(0)
  const [answering, setAnswering] = useState<ClarificationRound | null>(null)
  const loaded = useKept(`${requestId}-${version}-${round}`, (signal) => services.clarifications.ofRequest(requestId, signal))
  const rounds = loaded.value?.rounds ?? []
  const open = rounds.find((candidate) => candidate.status === 'Open')

  return (
    <>
      {loaded.error ? (
        <InfoCallout tone="warning" className="clarification-banner print-hidden">
          <p>{clt('banner.failed', { message: loaded.error })}</p>
          <button type="button" className="button button--small" onClick={loaded.retry}>
            {clt('banner.retry')}
          </button>
        </InfoCallout>
      ) : place === 'banner' ? (
        <ClarificationBanner requestId={requestId} from={from} rounds={rounds} canRevise={canRevise} onRespond={setAnswering} />
      ) : open ? (
        <Beside key={open.id} requestId={requestId} open={open} round={round} unsaved={unsaved} services={services} onRespond={() => setAnswering(open)} />
      ) : null}
      {answering ? (
        <RespondToClarificationDialog
          requestId={requestId}
          requestNumber={requestNumber}
          round={answering}
          services={services}
          onClose={() => setAnswering(null)}
          onAnswered={(saved) => {
            setAnswering(null)
            setRound((current) => current + 1)
            onAnswered(saved)
          }}
          onChanged={() => {
            setRound((current) => current + 1)
            onChanged()
          }}
        />
      ) : null}
    </>
  )
}

type BesideProps = { requestId: number; open: ClarificationRound; round: number; unsaved: boolean; services: ClarificationServices; onRespond: () => void }

/** The question next to the form that answers it. Saving the form is the revision; submitting the response sends it back. */
function Beside({ requestId, open, round, unsaved, services, onRespond }: BesideProps) {
  const thread = useThreadMessages(open.threadId, round, services.messages)
  const viewer = useMessageFileViewer(requestId, services.files)
  return (
    <Panel title={clt('beside.title')}>
      {open.reasonName ? <p className="hub__strong">{open.reasonName}</p> : null}
      <ClarificationConversation thread={thread} viewer={viewer} awaiting={null} />
      {open.allowedActions.includes('respond') ? (
        <>
          <p className="hub__note">{clt(unsaved ? 'beside.unsaved' : 'beside.text')}</p>
          <button type="button" className="button button--primary" disabled={unsaved} onClick={onRespond}>
            {clt('beside.submit')}
          </button>
        </>
      ) : null}
      {viewer.dialog}
    </Panel>
  )
}
