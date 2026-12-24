import { useEffect, useState } from 'react'
import { CircleAlert, Sparkles } from 'lucide-react'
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
import { RescheduleFooter } from './reschedule/RescheduleFooter.tsx'
import { RescheduleForm } from './reschedule/RescheduleForm.tsx'
import { crewMessage } from './reschedule/rescheduleForm.ts'
import { useReschedule } from './reschedule/useReschedule.ts'
import type { ChangeRequest, StepDecision } from './types.ts'
import { useChangeReasons, useChangeRequest, useRejectionReasons } from './useChangeRequest.ts'

/** What just happened on the page, for its banner. */
type Done = StepDecision | 'withdraw' | 'updated' | 'submitted' | 'draft' | 'crewNotified'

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
 * submitting: the action's form (Edit's or Reschedule's; Parts D and E add theirs, and until then a note that the page isn't ready). After: where the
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

  const reload = () => {
    frame.refresh()
    overview.refresh()
    loadedChange.refresh()
  }
  const finish = (what: Done) => {
    setDone({ what, at: Date.now() })
    reload()
  }

  const submitted = changeRequest && isOpen(changeRequest.status) ? changeRequest : null
  // The form is open: nothing waits for approval, and the viewer may do this now.
  const open = loadedChange.state.kind === 'loaded' && !submitted && detail !== null && detail.allowedActions.includes(action)
  const editing = open && action === 'edit'
  const rescheduling = open && action === 'reschedule'
  const edit = useEditRequest({ requestId: id, enabled: editing, service: changeRequestService, onDone: finish, onChanged: reload })
  const reschedule = useReschedule({
    requestId: id,
    version: detail?.version ?? null,
    enabled: rescheduling,
    service: changeRequestService,
    onDone: finish,
    onChanged: reload,
  })
  // Beside an open form, a finished change shows only when it has just finished here, or was rejected and may be sent again.
  const showing = done !== null && done.what !== 'draft' && done.what !== 'crewNotified'
  const shown = !(editing || rescheduling) || showing || changeRequest?.status === 'Rejected' ? changeRequest : null
  const reasonSet = action === 'edit' || action === 'reschedule' ? action : null
  const changeReasons = useChangeReasons(reasonSet ?? 'edit', reasonSet !== null && (shown?.changes.length ?? 0) > 0, changeRequestService)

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
  const subEvent = changeRequest?.submittedAt && (changeRequest.approval || submitted) ? changeRequest : null
  // The same rule as the Communication tab's Send Update to Crew.
  const canNotifyCrew =
    !detail.closed && detail.visibleTabs.includes('notes') && hasPermission(user.permissions, Permission.MedicalRequestsSendExternalUpdate)
  const canReschedule = detail.allowedActions.includes('reschedule')

  return (
    <ActionPageLayout
      requestId={id}
      action={action}
      from={from}
      detail={detail}
      dirty={(editing && edit.dirty) || (rescheduling && reschedule.dirty)}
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
            <RequestedChangesCard changeRequest={shown} reasons={changeReasons.state.kind === 'loaded' ? changeReasons.state.value : []} />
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
                <RescheduleForm detail={detail} reschedule={reschedule} />
                {detail.visibleTabs.includes('documents') ? (
                  <RequestDocumentsCard title={at('documents.title')} detail={detail} service={service} onChanged={reload} />
                ) : null}
              </>
            ) : (
              <LoadProblem loaded={reschedule.loaded} />
            )
          ) : submitted ? null : detail.allowedActions.includes(action) ? (
            // TODO(actions): the action's form, in its part (D: escalate, E: cancel).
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
