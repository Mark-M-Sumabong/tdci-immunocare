import { useEffect, useState } from 'react'
import { CircleAlert, Sparkles, TriangleAlert, Undo2 } from 'lucide-react'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { SuccessBanner } from '../../../../components/feedback/SuccessBanner.tsx'
import { ActionCard } from '../../../../components/layout/ActionCard.tsx'
import { Permission, hasPermission } from '../../../../auth/permissions.ts'
import { useSession } from '../../../../auth/sessionContext.ts'
import { appPaths, navigate, type RequestActionPageId, type RequestOrigin } from '../../../../routes/appRoute.ts'
import { apiRequestDetailService, type RequestDetailService } from '../../services/requestDetailService.ts'
import { isDraftReference } from '../../types/requestDetail.ts'
import { dt } from '../detailText.ts'
import { NextActionCard, TimelineCard } from '../sharedCards.tsx'
import { useRequestFrame, useRequestOverview, type Loaded } from '../useRequestDetail.ts'
import { ActionPageLayout } from './ActionPageLayout.tsx'
import { ApprovalProgress } from './ApprovalProgress.tsx'
import { ChangeLogCard } from './ChangeLogCard.tsx'
import { ChangeRequestStatusBanner } from './ChangeRequestStatusBanner.tsx'
import { ConfirmCommandDialog } from './ConfirmCommandDialog.tsx'
import { NotifyCrewButton } from './NotifyCrewButton.tsx'
import { RelatedDocumentsCard } from './RelatedDocumentsCard.tsx'
import { RequestDocumentsCard } from './RequestDocumentsCard.tsx'
import { RequestedChangesCard } from './RequestedChangesCard.tsx'
import { ACTION_KINDS } from './actionPages.ts'
import { at, isOpen, nextStep, subEventItem, subEventParent } from './actionText.ts'
import { apiChangeRequestService, type ChangeRequestService } from './changeRequestService.ts'
import { EditFooter } from './edit/EditFooter.tsx'
import { EditRequestForm } from './edit/EditRequestForm.tsx'
import { useEditRequest } from './edit/useEditRequest.ts'
import { EscalateFooter } from './escalate/EscalateFooter.tsx'
import { EscalateForm } from './escalate/EscalateForm.tsx'
import { EscalationView, type EscalationDone } from './escalate/EscalationView.tsx'
import { useEscalate } from './escalate/useEscalate.ts'
import { RescheduleFooter } from './reschedule/RescheduleFooter.tsx'
import { RescheduleForm } from './reschedule/RescheduleForm.tsx'
import { crewMessage } from './reschedule/rescheduleForm.ts'
import { useReschedule } from './reschedule/useReschedule.ts'
import type { ChangeRequest, StepDecision } from './types.ts'
import { useChangeReasons, useChangeRequest, useRejectionReasons } from './useChangeRequest.ts'

/** What just happened on the page, for its banner. */
type Done = StepDecision | EscalationDone | 'withdraw' | 'updated' | 'submitted' | 'draft' | 'crewNotified' | 'escalated' | 'escalationWithdrawn'

/** The reason list each page's change request uses. */
const REASON_SETS = { edit: 'edit', reschedule: 'reschedule', escalate: 'escalation', cancel: null } as const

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
 * submitting: the action's form (Part E adds Cancel's, and until then a note that the page isn't ready). After: where the
 * change stands, its approval or the escalation with the viewer's own buttons, and its files, for its author and for
 * whoever acts on it.
 */
export function RequestActionPage({
  id,
  action,
  from = null,
  onOpenDraft,
  service = apiRequestDetailService,
  changeRequestService = apiChangeRequestService,
}: RequestActionPageProps) {
  const { user } = useSession()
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
  const [done, setDone] = useState<{ what: Done; at: number } | null>(null)
  // The last escalation is finished and shown; this opens the form for a new one.
  const [escalatingAgain, setEscalatingAgain] = useState(false)
  const [withdrawing, setWithdrawing] = useState(false)

  const reload = () => {
    frame.refresh()
    overview.refresh()
    loadedChange.refresh()
  }
  const finish = (what: Done) => {
    setDone({ what, at: Date.now() })
    setEscalatingAgain(false)
    reload()
  }

  const submitted = changeRequest && isOpen(changeRequest.status) ? changeRequest : null
  // The form is open: nothing waits for approval, and the viewer may do this now.
  const open = loadedChange.state.kind === 'loaded' && !submitted && detail !== null && detail.allowedActions.includes(action)
  const editing = open && action === 'edit'
  const rescheduling = open && action === 'reschedule'
  // A finished escalation stays readable, with its resolution, until its viewer starts a new one.
  const ended = action === 'escalate' && (changeRequest?.status === 'Resolved' || changeRequest?.status === 'Closed')
  const escalating = open && action === 'escalate' && (!ended || escalatingAgain)
  const edit = useEditRequest({ requestId: id, enabled: editing, service: changeRequestService, onDone: finish, onChanged: reload })
  const reschedule = useReschedule({
    requestId: id,
    version: detail?.version ?? null,
    enabled: rescheduling,
    service: changeRequestService,
    onDone: finish,
    onChanged: reload,
  })
  const escalate = useEscalate({
    requestId: id,
    version: detail?.version ?? null,
    enabled: escalating,
    service: changeRequestService,
    onDone: finish,
    onChanged: reload,
  })
  // Beside an open form, a finished change shows only when it has just finished here, or was rejected and may be sent again.
  const showing = done !== null && done.what !== 'draft' && done.what !== 'crewNotified'
  const shown = !(editing || rescheduling || escalating) || showing || changeRequest?.status === 'Rejected' ? changeRequest : null
  const reasonSet = REASON_SETS[action]
  const changeReasons = useChangeReasons(reasonSet ?? 'edit', reasonSet !== null && ((shown?.changes.length ?? 0) > 0 || Boolean(shown?.escalation)), changeRequestService)
  const reasonNames = changeReasons.state.kind === 'loaded' ? changeReasons.state.value : []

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
  // A change applied without an approval is an ordinary edit: the versions list it, not the timeline.
  const subEvent = changeRequest?.submittedAt && (changeRequest.approval || changeRequest.escalation || submitted) ? changeRequest : null
  // The same rule as the Communication tab's Send Update to Crew.
  const canNotifyCrew =
    !detail.closed && detail.visibleTabs.includes('notes') && hasPermission(user.permissions, Permission.MedicalRequestsSendExternalUpdate)
  const canReschedule = detail.allowedActions.includes('reschedule')
  const canEscalate = detail.allowedActions.includes('escalate')
  const canWithdrawEscalation = submitted?.kind === 'Escalation' && submitted.allowedActions.includes('withdraw')

  return (
    <ActionPageLayout
      requestId={id}
      action={action}
      from={from}
      detail={detail}
      dirty={(editing && edit.dirty) || (rescheduling && reschedule.dirty) || (escalating && escalate.dirty)}
      footer={
        editing ? (
          <EditFooter edit={edit} />
        ) : action === 'reschedule' && (rescheduling || canNotifyCrew) ? (
          <div className="request-detail__footer-actions">
            {canNotifyCrew ? (
              <NotifyCrewButton requestId={id} crewName={detail.crew.displayName} message={crewMessage(changeRequest)} onSent={() => setDone({ what: 'crewNotified', at: Date.now() })} />
            ) : null}
            {rescheduling ? <RescheduleFooter reschedule={reschedule} /> : null}
          </div>
        ) : escalating ? (
          <div className="request-detail__footer-actions">
            <EscalateFooter escalate={escalate} />
          </div>
        ) : canWithdrawEscalation ? (
          <button type="button" className="button request-detail__action--danger" onClick={() => setWithdrawing(true)}>
            <Undo2 size={16} aria-hidden="true" />
            {at('escalate.withdraw.submit')}
          </button>
        ) : open && ended ? (
          <button
            type="button"
            className="button button--primary"
            onClick={() => {
              setDone(null)
              setEscalatingAgain(true)
            }}
          >
            <TriangleAlert size={16} aria-hidden="true" />
            {at('escalate.again')}
          </button>
        ) : undefined
      }
      rail={
        <>
          {timeline ? (
            <TimelineCard
              timeline={timeline}
              subEvent={
                subEvent?.submittedAt
                  ? { item: subEventItem(subEvent), after: subEventParent(timeline, subEvent.submittedAt) }
                  : undefined
              }
            />
          ) : overview.state.kind === 'loaded' ? null : (
            <LoadProblem loaded={overview} />
          )}
          {submitted ? <ChangeNextAction changeRequest={submitted} /> : nextAction ? <NextActionCard nextAction={nextAction} actions={[]} onAction={() => {}} /> : null}
          {action === 'edit' && detail.visibleTabs.includes('audit-trail') ? <ChangeLogCard requestId={id} version={detail.version} /> : null}
        </>
      }
    >
      {loadedChange.state.kind !== 'loaded' ? (
        <LoadProblem loaded={loadedChange} />
      ) : (
        <>
          {done ? <SuccessBanner key={done.at} title={at(`done.${done.what}`)} /> : null}
          {shown ? (
            <ChangeRequestStatusBanner
              changeRequest={shown}
              service={changeRequestService}
              onWithdrawn={() => finish('withdraw')}
              onChanged={reload}
            />
          ) : null}
          {shown && shown.changes.length > 0 && reasonSet ? (
            <RequestedChangesCard changeRequest={shown} reasons={reasonNames} />
          ) : null}
          {shown?.escalation && !escalating ? (
            <EscalationView
              detail={detail}
              changeRequest={shown}
              escalation={shown.escalation}
              reasons={reasonNames}
              service={changeRequestService}
              onDone={finish}
              onChanged={reload}
            />
          ) : null}
          {submitted?.kind === 'Escalation' && detail.visibleTabs.includes('documents') ? (
            <RequestDocumentsCard title={at('escalate.documents.title')} note={at('escalate.documents.note')} detail={detail} service={service} onChanged={reload} />
          ) : null}
          {submitted?.kind === 'Reschedule' ? (
            <InfoCallout title={at('reschedule.waiting')}>
              <p>{at('reschedule.notHeld')}</p>
            </InfoCallout>
          ) : null}
          {shown?.approval ? (
            <ApprovalProgress
              approval={shown.approval}
              reasons={reasons.state.kind === 'loaded' ? reasons.state.value : null}
              reasonsError={reasons.state.kind === 'error' ? reasons.state.message : null}
              service={changeRequestService}
              onDecided={finish}
              onChanged={reload}
            />
          ) : null}
          {shown && shown.attachments.length > 0 ? (
            // TODO(change-request-files): View, Download and upload come with their endpoints, in the first part that attaches files.
            <RelatedDocumentsCard requestId={id} files={shown.attachments} />
          ) : null}
          {editing ? (
            edit.source ? (
              <>
                <EditRequestForm
                  detail={detail}
                  edit={edit}
                  onReschedule={
                    canReschedule
                      ? () => navigate(appPaths.requestAction(id, 'reschedule', from))
                      : undefined
                  }
                />
                {detail.visibleTabs.includes('documents') ? (
                  <RequestDocumentsCard
                    title={at('edit.documents.title')}
                    detail={detail}
                    service={service}
                    onChanged={() => {
                      edit.loaded.refresh()
                      reload()
                    }}
                  />
                ) : null}
              </>
            ) : (
              <LoadProblem loaded={edit.loaded} />
            )
          ) : rescheduling ? (
            reschedule.source ? (
              <>
                <RescheduleForm detail={detail} reschedule={reschedule} onEscalate={canEscalate ? () => navigate(appPaths.requestAction(id, 'escalate', from)) : undefined} />
                {detail.visibleTabs.includes('documents') ? (
                  <RequestDocumentsCard title={at('documents.title')} detail={detail} service={service} onChanged={reload} />
                ) : null}
              </>
            ) : (
              <LoadProblem loaded={reschedule.loaded} />
            )
          ) : escalating ? (
            escalate.source ? (
              <>
                <EscalateForm detail={detail} escalate={escalate} />
                {detail.visibleTabs.includes('documents') ? (
                  <RequestDocumentsCard title={at('escalate.documents.title')} note={at('escalate.documents.note')} detail={detail} service={service} onChanged={reload} />
                ) : null}
              </>
            ) : (
              <LoadProblem loaded={escalate.loaded} />
            )
          ) : submitted || ended ? null : detail.allowedActions.includes(action) ? (
            // TODO(actions): Cancel's form, in Part E.
            <InfoCallout title={at('notReady.title')}>
              <p>{at('notReady.text')}</p>
            </InfoCallout>
          ) : changeRequest ? null : (
            <InfoCallout title={at('notAvailable.title')}>
              <p>{at('notAvailable.text')}</p>
            </InfoCallout>
          )}
          {withdrawing && changeRequest ? (
            <ConfirmCommandDialog
              texts="escalate.withdraw"
              tone="danger"
              send={() => changeRequestService.withdraw(changeRequest.id, changeRequest.version)}
              onClose={() => setWithdrawing(false)}
              onDone={() => {
                setWithdrawing(false)
                finish('escalationWithdrawn')
              }}
              onChanged={reload}
            />
          ) : null}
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
