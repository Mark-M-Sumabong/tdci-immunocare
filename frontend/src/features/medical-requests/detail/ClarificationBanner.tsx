import { FilePenLine, MessagesSquare, Reply } from 'lucide-react'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { appPaths, navigate, type RequestOrigin } from '../../../routes/appRoute.ts'
import { clt, nameOr } from '../approvals/clarifications/clarificationText.ts'
import { RevisionDiff } from '../approvals/clarifications/RevisionDiff.tsx'
import type { ClarificationRound } from '../approvals/types.ts'
import { formatMoment } from '../create/format.ts'

type ClarificationBannerProps = {
  requestId: number
  from: RequestOrigin | null
  rounds: readonly ClarificationRound[]
  /** The user may change this request, so its answer can be a revision. */
  canRevise: boolean
  onRespond: (round: ClarificationRound) => void
}

/**
 * On the request page, while it waits for approval: the open question with the ways to answer it, or, once answered,
 * what changed. Nothing without either.
 */
export function ClarificationBanner({ requestId, from, rounds, canRevise, onRespond }: ClarificationBannerProps) {
  const open = rounds.find((round) => round.status === 'Open')
  const answered = open ? undefined : rounds.find((round) => round.status === 'Answered')
  const round = open ?? answered
  if (!round) {
    return null
  }
  const mine = round.allowedActions.includes('respond')
  const read = (
    <button type="button" className="button button--small" onClick={() => navigate(appPaths.requestTab(requestId, 'notes', from))}>
      <MessagesSquare size={14} aria-hidden="true" />
      {clt('banner.read')}
    </button>
  )
  return (
    <div className="print-hidden clarification-banner">
      {open ? (
        <InfoCallout tone="warning" title={clt(open.time?.overdue ? 'banner.openLate' : 'banner.open', { name: nameOr(open.requestedByName), time: formatMoment(open.dueAt) })}>
          {open.reasonName ? <p className="hub__strong">{open.reasonName}</p> : null}
          <p>{mine ? clt(canRevise ? 'banner.toAnswer' : 'banner.toAnswerOnly') : clt('banner.waiting', { names: open.recipientNames.join(', ') || clt('someone') })}</p>
          <div className="clarification-banner__actions">
            {mine ? (
              <button type="button" className="button button--small button--primary" onClick={() => onRespond(open)}>
                <Reply size={14} aria-hidden="true" />
                {clt('banner.reply')}
              </button>
            ) : null}
            {mine && canRevise ? (
              <button type="button" className="button button--small" onClick={() => navigate(appPaths.requestAction(requestId, 'edit', from))}>
                <FilePenLine size={14} aria-hidden="true" />
                {clt('banner.revise')}
              </button>
            ) : null}
            {read}
          </div>
        </InfoCallout>
      ) : (
        <InfoCallout title={clt('banner.answered', { name: nameOr(round.answeredByName), time: round.answeredAt ? formatMoment(round.answeredAt) : '' })}>
          <p>{clt('banner.answeredText')}</p>
          <RevisionDiff changes={round.changes} />
          <div className="clarification-banner__actions">{read}</div>
        </InfoCallout>
      )}
    </div>
  )
}
