import { useCallback, useState, type ReactNode } from 'react'
import { useSession } from '../../../../../auth/sessionContext.ts'
import { FormPanelHost } from '../../../../../components/FormPanelHost.tsx'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { appPaths, navigate } from '../../../../../routes/appRoute.ts'
import { useUnsavedChanges } from '../../../detail/actions/useUnsavedChanges.tsx'
import { CancelDialog } from '../../../detail/CancelDialog.tsx'
import { CheckInDialog } from '../../../detail/CheckInDialog.tsx'
import { ConfirmScheduleDialog } from '../../../detail/ConfirmScheduleDialog.tsx'
import { DecisionDialog } from '../../../detail/DecisionDialog.tsx'
import { FinalizeDialog } from '../../../detail/FinalizeDialog.tsx'
import { RecordResultsDialog } from '../../../detail/RecordResultsDialog.tsx'
import { problemText } from '../../../detail/tabs/communication/communicationText.ts'
import '../../../detail/tabs/communication/communicationTab.css'
import { NoteItemDialog } from '../../../detail/tabs/communication/notes/NoteItemDialog.tsx'
import { apiCommunicationServices } from '../../../detail/tabs/communication/services/index.ts'
import { UpdateProgressDialog } from '../../../detail/UpdateProgressDialog.tsx'
import { UploadDocumentDialog } from '../../../detail/UploadDocumentDialog.tsx'
import { useRequestOverview } from '../../../detail/useRequestDetail.ts'
import { followLink } from '../../../list/followLink.ts'
import { apiRequestDetailService } from '../../../services/requestDetailService.ts'
import { isRestrictedDocument, type ReadableStageDocument, type RequestOverview } from '../../../types/requestDetail.ts'
import type { TrackingServices } from '../../services/index.ts'
import type { RelatedActions, RequestTracking } from '../../types.ts'
import { ft } from '../flowText.ts'
import { AssignNotifyForm } from './AssignNotifyForm.tsx'
import { CancelPanel, ReschedulePanel } from './ChangeRequestPanels.tsx'
import { LinkedRequestsList, LinkRequestForm } from './LinkRequestForm.tsx'
import { needsOverview, type ActionDone } from './relatedActions.ts'
import { SendCrewReminderForm } from './SendCrewReminderForm.tsx'

type ActionPanelProps = {
  /** An action the server offers this viewer. */
  code: string
  view: RequestTracking
  reminder: RelatedActions['reminder']
  services: TrackingServices
  onClose: () => void
  /** `stay` keeps the form open, e.g. after saving a draft. */
  onDone: (done: ActionDone, stay?: boolean) => void
  onChanged: () => void
}

/**
 * The chosen action's form (decision 7): the request page's own component, with its checks and its command, drawn in
 * place. Record Results and Correct Results stay a dialog over the page, as clinical data shouldn't stay open beside other panels.
 */
export function ActionPanel(props: ActionPanelProps) {
  const { code, view, reminder, services, onClose, onDone, onChanged } = props
  const { user } = useSession()
  const detail = view.frame
  const { id } = detail
  const overview = useRequestOverview(id, needsOverview(code))
  const reload = () => {
    onChanged()
    overview.refresh()
  }
  // Asks first when the form has unsaved changes, as leaving its page does.
  const leave = () => navigate(appPaths.trackRequest(id, 'actions'))
  const common = { requestId: id, requestNumber: detail.requestNumber, service: apiRequestDetailService, onClose, onChanged: reload }

  switch (code) {
    case 'reschedule':
      return <ReschedulePanel detail={detail} onClose={leave} onChanged={onChanged} onDone={(what) => onDone({ kind: what }, what === 'draft')} />
    case 'cancel':
      return detail.status === 'PendingApproval' ? (
        <PanelForm>
          <CancelDialog {...common} version={detail.version} onCancelled={() => onDone({ kind: 'cancelled' })} />
        </PanelForm>
      ) : (
        <CancelPanel detail={detail} onClose={leave} onChanged={onChanged} onDone={(what) => onDone({ kind: what }, what === 'draft')} />
      )
    case 'approve':
    case 'reject':
      return (
        <PanelForm>
          <DecisionDialog
            {...common}
            decision={code}
            version={detail.version}
            onDecided={(result) => onDone({ kind: result.status === 'Rejected' ? 'rejected' : 'approved' })}
            onOpenDocuments={() => navigate(appPaths.trackRequest(id, 'details', 'documents-results'))}
          />
        </PanelForm>
      )
    case 'upload-document':
      return (
        <PanelForm>
          <UploadDocumentDialog
            {...common}
            preferredTypeCode={detail.status === 'InProgress' ? 'MEDICAL_EXAM_REPORT' : undefined}
            onUploaded={(document) => onDone({ kind: 'uploaded', document })}
          />
        </PanelForm>
      )
    case 'assign':
      return (
        <PanelForm>
          <AssignNotifyForm id={id} assignee={view.assignee} service={services.commands} onClose={onClose} onDone={onDone} onChanged={onChanged} />
        </PanelForm>
      )
    case 'remind-crew':
      return (
        <PanelForm>
          <SendCrewReminderForm
            id={id}
            crewName={detail.crew.displayName}
            templates={reminder?.templates ?? []}
            service={services.commands}
            onClose={onClose}
            onDone={onDone}
            onChanged={onChanged}
          />
        </PanelForm>
      )
    case 'link':
      return (
        <>
          <PanelForm>
            <LinkRequestForm
              id={id}
              crewId={detail.crew.id}
              requests={services.requests}
              service={services.commands}
              onClose={onClose}
              onDone={onDone}
              onChanged={onChanged}
            />
          </PanelForm>
          <LinkedRequestsList id={id} links={view.links} service={services.commands} onDone={(done) => onDone(done, true)} onChanged={onChanged} />
        </>
      )
    case 'add-note':
      return (
        <>
          <PanelForm>
            <NoteItemDialog
              requestId={id}
              services={apiCommunicationServices}
              target={{ mode: 'create', kind: 'KeyNote', source: null }}
              me={{ userId: user.userId, name: user.displayName }}
              onCreate={async (input, key) => {
                try {
                  await apiCommunicationServices.noteItems.create(id, input, key)
                  onDone({ kind: 'noteAdded' })
                  return null
                } catch (problem) {
                  return problemText(problem)
                }
              }}
              onUpdate={async () => null}
              onClose={onClose}
            />
          </PanelForm>
          {detail.visibleTabs.includes('notes') ? <OpenConversation id={id} /> : null}
        </>
      )
    case 'confirm-schedule':
    case 'check-in':
    case 'update-progress':
    case 'record-results':
    case 'correct-results':
    case 'finalize': {
      const { state } = overview
      if (state.kind === 'loading') {
        return <p role="status">{ft('actions.opening')}</p>
      }
      if (state.kind !== 'loaded') {
        return (
          <InfoCallout tone="danger">
            <p>{ft('actions.openFailed')}</p>
            <button type="button" className="button button--small" onClick={overview.retry}>
              {ft('view.retry')}
            </button>
          </InfoCallout>
        )
      }
      return <StageForm {...props} code={code} common={common} overview={state.value} />
    }
    default:
      // An action this screen doesn't know yet (a newer server).
      return <NotAvailable />
  }
}

export function NotAvailable() {
  return (
    <InfoCallout title={ft('actions.notAvailable')}>
      <p>{ft('actions.notAvailableText')}</p>
    </InfoCallout>
  )
}

type StageFormProps = ActionPanelProps & {
  code: 'confirm-schedule' | 'check-in' | 'update-progress' | 'record-results' | 'correct-results' | 'finalize'
  common: { requestId: number; requestNumber: string; service: typeof apiRequestDetailService; onClose: () => void; onChanged: () => void }
  overview: RequestOverview
}

/** The next-step commands whose forms start from the request's appointment, procedures or documents. */
function StageForm({ code, view, common, overview, onClose, onDone }: StageFormProps) {
  const detail = view.frame
  // Opened from Finalize's checklist: the type to upload first. Then Finalize opens again and reads its checklist anew.
  const [uploading, setUploading] = useState<string | null>(null)
  const sections = overview.sections
  const schedule = sections.flatMap((section) => (section.type === 'clinicScheduleDetails' ? [section.data] : []))[0]
  const progress = sections.flatMap((section) => (section.type === 'examinationProgress' ? [section.data] : []))[0]
  const results = sections.flatMap((section) => (section.type === 'resultsClearanceDetails' ? [section.data] : []))[0]
  const documents = sections.flatMap((section) => (section.type === 'stageDocuments' ? section.data.documents : []))
  const readable = documents.filter((document): document is ReadableStageDocument => !isRestrictedDocument(document))
  const canUpload = detail.allowedActions.includes('upload-document')
  const form = { ...common, version: detail.version }

  if (code === 'confirm-schedule') {
    return (
      <PanelForm>
        <ConfirmScheduleDialog
          {...form}
          confirmations={readable.filter((document) => document.stage === 'clinic-scheduling')}
          onConfirmed={() => onDone({ kind: 'confirmed' })}
        />
      </PanelForm>
    )
  }
  if (code === 'check-in' && schedule) {
    return (
      <PanelForm>
        <CheckInDialog {...form} schedule={schedule} onCheckedIn={() => onDone({ kind: 'checkedIn' })} />
      </PanelForm>
    )
  }
  if (code === 'update-progress' && progress) {
    return (
      <PanelForm>
        <UpdateProgressDialog
          {...form}
          procedures={progress.procedures}
          checkedInAt={schedule?.checkedInAt ?? null}
          timeZoneId={schedule?.timeZoneId ?? null}
          onUpdated={() => onDone({ kind: 'progressUpdated' })}
        />
      </PanelForm>
    )
  }
  if (code === 'record-results' && schedule) {
    return (
      <>
        <p className="hub__note">{ft('actions.inDialog')}</p>
        <RecordResultsDialog
          mode="record"
          {...form}
          documents={readable}
          restrictedDocuments={documents.length - readable.length}
          canUpload={canUpload}
          checkedInAt={schedule.checkedInAt ?? null}
          timeZoneId={schedule.timeZoneId}
          onSaved={() => onDone({ kind: 'resultsRecorded' })}
        />
      </>
    )
  }
  if (code === 'correct-results') {
    return (
      <>
        <p className="hub__note">{ft('actions.inDialog')}</p>
        <RecordResultsDialog
          mode="correct"
          {...common}
          documents={readable}
          restrictedDocuments={documents.length - readable.length}
          canUpload={canUpload}
          onSaved={() => onDone({ kind: 'resultsCorrected' })}
        />
      </>
    )
  }
  if (code === 'finalize') {
    const back = () => {
      setUploading(null)
      common.onChanged()
    }
    return uploading ? (
      <PanelForm key="upload">
        <UploadDocumentDialog {...common} preferredTypeCode={uploading} onClose={back} onUploaded={back} />
      </PanelForm>
    ) : (
      <PanelForm key="finalize">
        <FinalizeDialog
          {...form}
          crewName={detail.crew.displayName}
          outcome={detail.outcome}
          validUntil={results?.validUntil ?? null}
          onUpload={canUpload ? setUploading : undefined}
          onClose={onClose}
          onFinalized={(_, team) => onDone({ kind: 'finalized', team })}
        />
      </PanelForm>
    )
  }
  return <NotAvailable />
}

/** Draws a dialog's form in place, and asks before it is left once something was entered. */
function PanelForm({ children }: { children: ReactNode }) {
  const [touched, setTouched] = useState(false)
  const onTouched = useCallback(() => setTouched(true), [])
  const unsaved = useUnsavedChanges(touched)
  return (
    <>
      <FormPanelHost onTouched={onTouched}>{children}</FormPanelHost>
      {unsaved}
    </>
  )
}

function OpenConversation({ id }: { id: number }) {
  const href = appPaths.trackRequest(id, 'details', 'notes-communication')
  return (
    <p className="hub__note">
      <a href={href} onClick={(event) => followLink(event, href)}>
        {ft('actions.openConversation')}
      </a>
    </p>
  )
}
