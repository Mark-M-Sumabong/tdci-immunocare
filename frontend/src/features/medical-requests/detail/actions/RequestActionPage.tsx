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
import { formatMoment } from '../../create/format.ts'
import { dt } from '../detailText.ts'
import { CancellationDetailsCard } from '../overviewCards.tsx'
import { RequestClarification } from '../RequestClarification.tsx'
import { NextActionCard, TimelineCard } from '../sharedCards.tsx'
import { usePrintTime } from '../usePrintTime.ts'
import { useRequestFrame, useRequestOverview, type Loaded } from '../useRequestDetail.ts'
import { ActionPageLayout } from './ActionPageLayout.tsx'
import { ApprovalProgress } from './ApprovalProgress.tsx'
import { ChangeLogCard } from './ChangeLogCard.tsx'
import { ChangeRequestStatusBanner } from './ChangeRequestStatusBanner.tsx'
import { ConfirmCommandDialog } from './ConfirmCommandDialog.tsx'
import { ImpactChecklist } from './ImpactChecklist.tsx'
import { NotifyCrewButton } from './NotifyCrewButton.tsx'
import { RelatedDocumentsCard } from './RelatedDocumentsCard.tsx'
import { RequestDocumentsCard } from './RequestDocumentsCard.tsx'
import { RequestedChangesCard } from './RequestedChangesCard.tsx'
import { ACTION_KINDS, pageOf } from './actionPages.ts'
import { at, isOpen, nextStep, subEventItem, subEventParent } from './actionText.ts'
import { apiChangeRequestService, type ChangeRequestService } from './changeRequestService.ts'
import { CancelFooter } from './cancel/CancelFooter.tsx'
import { CancelForm } from './cancel/CancelForm.tsx'
import { CancellationCard } from './cancel/CancellationCard.tsx'
import { CancellationSummaryFooter } from './cancel/CancellationSummaryFooter.tsx'
import { ReopenDialog } from './cancel/ReopenDialog.tsx'
import { ReopenLinks } from './cancel/ReopenLinks.tsx'
import { ReopenSection } from './cancel/ReopenSection.tsx'
import { cancellationImpact } from './cancel/cancellationForm.ts'
import { useCancelRequest } from './cancel/useCancelRequest.ts'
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
import type { StepDecision } from './types.ts'
import { useChangeReasons, useChangeRequest, useRejectionReasons } from './useChangeRequest.ts'

/** What just happened on the page, for its banner. */
type Done = StepDecision | EscalationDone | 'withdraw' | 'updated' | 'submitted' | 'draft' | 'crewNotified' | 'escalated' | 'escalationWithdrawn' | 'reopenRequested' | 'answered' | 'answeredClinical'

/** The reason list each page's change request uses. */
const REASON_SETS = { edit: 'edit', reschedule: 'reschedule', escalate: 'escalation', cancel: 'cancellation' } as const

/** Every cancelled request ends the same way, also one cancelled at once, without a change request. */
const CANCELLATION_APPLIED = { kind: 'Cancellation', status: 'Applied', approval: null } as const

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
 * submitting: the action's form. After: where the change stands, its approval or the escalation with the viewer's own
 * buttons, and its files, for its author and for whoever acts on it. A cancelled request keeps its Cancel page, with its
 * summary and its reopening.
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
  const [reopening, setReopening] = useState(false)
  const cancelled = action === 'cancel' && detail?.status === 'Cancelled'
  const loadedReopen = useChangeRequest(id, 'Reopen', cancelled, changeRequestService)
  const reopen = cancelled && loadedReopen.state.kind === 'loaded' ? loadedReopen.state.value : null
  const printedAt = usePrintTime()

  const reload = () => {
    frame.refresh()
    overview.refresh()
    loadedChange.refresh()
    loadedReopen.refresh()
  }
  const finish = (what: Done) => {
    setDone({ what, at: Date.now() })
    setEscalatingAgain(false)
    reload()
  }

  const submitted = changeRequest && isOpen(changeRequest.status) ? changeRequest : null
  // The form is open: nothing waits for approval, and the viewer may do this now.
  const open = loadedChange.state.kind === 'loaded' && !submitted && detail !== null && detail.allowedActions.includes(action) && pageOf(action, detail.status) !== null
  const editing = open && action === 'edit'
  const rescheduling = open && action === 'reschedule'
  const cancelling = open && action === 'cancel'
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
  const cancel = useCancelRequest({
    requestId: id,
    version: detail?.version ?? null,
    enabled: cancelling,
    service: changeRequestService,
    onDone: finish,
    onChanged: reload,
  })
  // Beside an open form, a finished change shows only when it has just finished here, or was rejected and may be sent again.
  const showing = done !== null && done.what !== 'draft' && done.what !== 'crewNotified'
  const shown = !(editing || rescheduling || escalating || cancelling) || showing || changeRequest?.status === 'Rejected' ? changeRequest : null
  const reasonSet = REASON_SETS[action]
  const changeReasons = useChangeReasons(
    reasonSet,
    (shown?.changes.length ?? 0) > 0 || Boolean(shown?.escalation) || shown?.kind === 'Cancellation',
    changeRequestService,
  )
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
  const cancellationRecord = cancelled ? sections.flatMap((section) => (section.type === 'cancellationDetails' ? [section.data] : []))[0] : undefined
  // Once a request is cancelled, its reopening comes next, then the cancellation itself.
  const nextChange = submitted ?? (reopen && (isOpen(reopen.status) || reopen.status === 'Applied') ? reopen : cancelled ? CANCELLATION_APPLIED : null)
  const canWithdrawEscalation = submitted?.kind === 'Escalation' && submitted.allowedActions.includes('withdraw')

  return (
    <ActionPageLayout
      requestId={id}
      action={action}
      from={from}
      detail={detail}
      dirty={(editing && edit.dirty) || (rescheduling && reschedule.dirty) || (escalating && escalate.dirty) || (cancelling && cancel.dirty)}
      backToList={cancelled}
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
        ) : cancelling ? (
          <div className="request-detail__footer-actions">
            <CancelFooter cancel={cancel} />
          </div>
        ) : cancelled || submitted?.kind === 'Cancellation' ? (
          <CancellationSummaryFooter onReopen={detail.allowedActions.includes('reopen') ? () => setReopening(true) : undefined} />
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
          {nextChange ? <ChangeNextAction changeRequest={nextChange} /> : nextAction ? <NextActionCard nextAction={nextAction} actions={[]} onAction={() => {}} /> : null}
          {editing && detail.status === 'PendingApproval' ? (
            <RequestClarification
              requestId={id}
              requestNumber={detail.requestNumber}
              version={detail.version}
              place="beside"
              unsaved={edit.dirty}
              onAnswered={({ looksClinical }) => finish(looksClinical ? 'answeredClinical' : 'answered')}
              onChanged={reload}
            />
          ) : null}
          {action === 'edit' && detail.visibleTabs.includes('audit-trail') ? <ChangeLogCard requestId={id} version={detail.version} /> : null}
        </>
      }
    >
      {loadedChange.state.kind !== 'loaded' ? (
        <LoadProblem loaded={loadedChange} />
      ) : (
        <>
          {action === 'cancel' ? <p className="print-only request-detail__printed">{dt('printed', { time: formatMoment(printedAt) })}</p> : null}
          {done ? <SuccessBanner key={done.at} title={at(`done.${done.what}`)} /> : null}
          {cancelled ? <ReopenLinks detail={detail} from={from} /> : null}
          {cancelled && loadedReopen.state.kind === 'error' ? <LoadProblem loaded={loadedReopen} /> : null}
          {reopen ? (
            <ReopenSection changeRequest={reopen} service={changeRequestService} onDecided={finish} onWithdrawn={() => finish('withdraw')} onChanged={reload} />
          ) : null}
          {shown ? (
            <ChangeRequestStatusBanner
              changeRequest={shown}
              service={changeRequestService}
              onWithdrawn={() => finish('withdraw')}
              onChanged={reload}
            />
          ) : null}
          {shown && shown.changes.length > 0 ? (
            <RequestedChangesCard changeRequest={shown} reasons={reasonNames} />
          ) : null}
          {shown?.kind === 'Cancellation' ? (
            <CancellationCard changeRequest={shown} reasons={reasonNames} />
          ) : cancellationRecord ? (
            // Cancelled at once, before its approval: there is no change request.
            <CancellationDetailsCard cancellation={cancellationRecord} />
          ) : null}
          {shown?.impact ? <ImpactChecklist title={at('cancel.impactTitle')} checks={cancellationImpact(shown.impact)} /> : null}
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
              title={shown.kind === 'Cancellation' ? at('cancel.workflow.title') : undefined}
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
          {(submitted?.kind === 'Cancellation' || cancelled) && detail.visibleTabs.includes('documents') ? (
            <RequestDocumentsCard title={at('documents.title')} note={at('cancel.documents.note')} detail={detail} service={service} onChanged={reload} />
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
          ) : cancelling ? (
            cancel.source ? (
              <>
                <CancelForm cancel={cancel} />
                {detail.visibleTabs.includes('documents') ? (
                  <RequestDocumentsCard title={at('documents.title')} note={at('cancel.documents.note')} detail={detail} service={service} onChanged={reload} />
                ) : null}
              </>
            ) : (
              <LoadProblem loaded={cancel.loaded} />
            )
          ) : submitted || ended || cancelled ? null : detail.allowedActions.includes(action) ? (
            // Only Cancel, while the request waits for approval: it is immediate, in its dialog on the request page.
            <InfoCallout title={at('cancel.immediate.title')}>
              <p>{at('cancel.immediate.text')}</p>
              <button type="button" className="button button--small" onClick={() => navigate(appPaths.request(id, from))}>
                {at('cancel.immediate.open')}
              </button>
            </InfoCallout>
          ) : changeRequest ? null : (
            <InfoCallout title={at('notAvailable.title')}>
              <p>{at('notAvailable.text')}</p>
            </InfoCallout>
          )}
          {reopening ? (
            <ReopenDialog
              requestId={id}
              requestNumber={detail.requestNumber}
              version={detail.version}
              service={changeRequestService}
              onClose={() => setReopening(false)}
              onDone={() => {
                setReopening(false)
                finish('reopenRequested')
              }}
              onChanged={reload}
            />
          ) : null}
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
function ChangeNextAction({ changeRequest }: { changeRequest: Parameters<typeof nextStep>[0] }) {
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
