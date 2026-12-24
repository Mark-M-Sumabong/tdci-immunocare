import { useEffect, useState } from 'react'
import { CircleAlert, Sparkles } from 'lucide-react'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { SuccessBanner } from '../../../../components/feedback/SuccessBanner.tsx'
import { ActionCard } from '../../../../components/layout/ActionCard.tsx'
import type { RequestActionPageId, RequestOrigin } from '../../../../routes/appRoute.ts'
import { apiRequestDetailService, type RequestDetailService } from '../../services/requestDetailService.ts'
import { isDraftReference } from '../../types/requestDetail.ts'
import { dt } from '../detailText.ts'
import { NextActionCard, TimelineCard } from '../sharedCards.tsx'
import { useRequestFrame, useRequestOverview, type Loaded } from '../useRequestDetail.ts'
import { ActionPageLayout } from './ActionPageLayout.tsx'
import { ApprovalProgress } from './ApprovalProgress.tsx'
import { ChangeRequestStatusBanner } from './ChangeRequestStatusBanner.tsx'
import { RelatedDocumentsCard } from './RelatedDocumentsCard.tsx'
import { ACTION_KINDS } from './actionPages.ts'
import { at, isOpen, nextStep, subEventItem, subEventParent } from './actionText.ts'
import { apiChangeRequestService, type ChangeRequestService } from './changeRequestService.ts'
import type { ChangeRequest, StepDecision } from './types.ts'
import { useChangeRequest, useRejectionReasons } from './useChangeRequest.ts'

type RequestActionPageProps = {
  id: number
  action: RequestActionPageId
  from?: RequestOrigin | null
  /** The request is still the caller's draft: open it in the wizard instead. */
  onOpenDraft: (draftId: number) => void
  /** Both default to the real API. */
  service?: RequestDetailService
  changeRequestService?: ChangeRequestService
}

/**
 * `/medical-requests/{id}/edit`, `/reschedule`, `/escalate` and `/cancel` (medical-request-actions.md, Part 2). Before
 * submitting: the action's form, which Parts B to E add; until then a note that the page isn't ready. After: where the
 * change stands, its approval with the viewer's own buttons, and its files, for its author and for its approvers.
 */
export function RequestActionPage({
  id,
  action,
  from = null,
  onOpenDraft,
  service = apiRequestDetailService,
  changeRequestService = apiChangeRequestService,
}: RequestActionPageProps) {
  const frame = useRequestFrame(id, service)
  const loadedFrame = frame.state.kind === 'loaded' ? frame.state.value : null
  const detail = loadedFrame && !isDraftReference(loadedFrame) ? loadedFrame : null
  const draftId = loadedFrame && isDraftReference(loadedFrame) ? loadedFrame.id : null
  useEffect(() => {
    if (draftId !== null) {
      onOpenDraft(draftId)
    }
  }, [draftId, onOpenDraft])

  const overview = useRequestOverview(id, detail !== null, service)
  const loadedChange = useChangeRequest(id, ACTION_KINDS[action], detail !== null, changeRequestService)
  const changeRequest = loadedChange.state.kind === 'loaded' ? loadedChange.state.value : null
  const reasons = useRejectionReasons(Boolean(changeRequest?.approval), changeRequestService)
  const [done, setDone] = useState<StepDecision | 'withdraw' | null>(null)

  const reload = () => {
    frame.refresh()
    overview.refresh()
    loadedChange.refresh()
  }
  const finish = (what: StepDecision | 'withdraw') => {
    setDone(what)
    reload()
  }

  if (!detail) {
    return (
      <ActionPageLayout requestId={id} action={action} from={from} detail={null}>
        {draftId !== null ? <p role="status">{dt('openingDraft')}</p> : <LoadProblem loaded={frame} />}
      </ActionPageLayout>
    )
  }

  const sections = overview.state.kind === 'loaded' ? overview.state.value.sections : []
  const timeline = sections.flatMap((section) => (section.type === 'requestTimeline' ? [section.data.items] : []))[0]
  const nextAction = sections.flatMap((section) => (section.type === 'nextAction' ? [section.data] : []))[0]
  const submitted = changeRequest && isOpen(changeRequest.status) ? changeRequest : null

  return (
    <ActionPageLayout
      requestId={id}
      action={action}
      from={from}
      detail={detail}
      rail={
        <>
          {timeline ? (
            <TimelineCard
              timeline={timeline}
              subEvent={
                changeRequest?.submittedAt
                  ? { item: subEventItem(changeRequest), after: subEventParent(timeline, changeRequest.submittedAt) }
                  : undefined
              }
            />
          ) : overview.state.kind === 'loaded' ? null : (
            <LoadProblem loaded={overview} />
          )}
          {submitted ? <ChangeNextAction changeRequest={submitted} /> : nextAction ? <NextActionCard nextAction={nextAction} actions={[]} onAction={() => {}} /> : null}
        </>
      }
    >
      {loadedChange.state.kind !== 'loaded' ? (
        <LoadProblem loaded={loadedChange} />
      ) : (
        <>
          {done ? <SuccessBanner key={done} title={at(`done.${done}`)} /> : null}
          {changeRequest ? (
            <ChangeRequestStatusBanner
              changeRequest={changeRequest}
              service={changeRequestService}
              onWithdrawn={() => finish('withdraw')}
              onChanged={reload}
            />
          ) : null}
          {changeRequest?.approval ? (
            <ApprovalProgress
              approval={changeRequest.approval}
              reasons={reasons.state.kind === 'loaded' ? reasons.state.value : null}
              reasonsError={reasons.state.kind === 'error' ? reasons.state.message : null}
              service={changeRequestService}
              onDecided={finish}
              onChanged={reload}
            />
          ) : null}
          {changeRequest && changeRequest.attachments.length > 0 ? (
            // TODO(change-request-files): View, Download and upload come with their endpoints, in the first part that attaches files.
            <RelatedDocumentsCard requestId={id} files={changeRequest.attachments} />
          ) : null}
          {submitted ? null : detail.allowedActions.includes(action) ? (
            // TODO(actions): the action's form, in its part (B: edit, C: reschedule, D: escalate, E: cancel).
            <InfoCallout title={at('notReady.title')}>
              <p>{at(action === 'escalate' ? 'notReady.escalate' : 'notReady.text')}</p>
            </InfoCallout>
          ) : changeRequest ? null : (
            <InfoCallout title={at('notAvailable.title')}>
              <p>{at('notAvailable.text')}</p>
            </InfoCallout>
          )}
        </>
      )}
    </ActionPageLayout>
  )
}

/** The Next Action card while a change request is open. */
function ChangeNextAction({ changeRequest }: { changeRequest: ChangeRequest }) {
  const next = nextStep(changeRequest)
  return (
    <ActionCard
      title={at('next.title')}
      titleIcon={<Sparkles size={18} aria-hidden="true" />}
      heading={next.heading}
      description={<p>{next.description}</p>}
      tone={next.tone}
    />
  )
}

/** Loading, or why it failed, with a retry where one can help. */
function LoadProblem<T>({ loaded }: { loaded: Loaded<T> }) {
  const { state, retry } = loaded
  if (state.kind === 'loading' || state.kind === 'loaded') {
    return (
      <p className="request-detail__status" role="status">
        {at('loading')}
      </p>
    )
  }
  return (
    <div className="request-detail__problem" role="alert">
      <CircleAlert size={18} aria-hidden="true" />
      <p>
        {state.kind === 'not-found' ? dt('problems.notFound') : state.kind === 'forbidden' ? dt('problems.forbidden') : at('loadFailed', { message: state.message })}
      </p>
      {state.kind === 'error' ? (
        <button type="button" className="button button--small" onClick={retry}>
          {at('retry')}
        </button>
      ) : null}
    </div>
  )
}
