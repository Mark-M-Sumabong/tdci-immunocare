import { ArrowLeft, ArrowRight, CheckCircle2, CircleAlert, ClipboardPen, RefreshCw, Save, Trash2 } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { hasPermission, Permission } from '../../../../auth/permissions.ts'
import { useSession } from '../../../../auth/sessionContext.ts'
import { Dialog } from '../../../../components/Dialog.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../../../components/layout/PageHeader.tsx'
import { Stepper } from '../../../../components/wizard/Stepper.tsx'
import { WizardFooter } from '../../../../components/wizard/WizardFooter.tsx'
import { appPaths, navigate, onAddressChange, readRoute } from '../../../../routes/appRoute.ts'
import { hasLeaveGuard } from '../../../../routes/leaveGuard.ts'
import { useUnsavedChanges } from '../../../medical-requests/detail/actions/useUnsavedChanges.tsx'
import { ApiProblem } from '../../../medical-requests/services/http.ts'
import { localToday } from '../../../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../../../medical-requests/tracking/hub/useKept.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { hasErrors } from '../../create/recordForm.ts'
import type { WizardOptions } from '../../create/types.ts'
import { ct } from '../../create/wizardText.ts'
import { recordRights } from '../../hub/recordRights.ts'
import { ht, rt } from '../../hub/recordsText.ts'
import { useRecordFileViewer } from '../../hub/useRecordFileViewer.tsx'
import { apiRecordUpdateServices, type RecordUpdateServices } from '../../services/index.ts'
import { AttachDocumentsStep } from './AttachDocumentsStep.tsx'
import { CompleteStep } from './CompleteStep.tsx'
import { RequestDetailsStep } from './RequestDetailsStep.tsx'
import { ReviewSubmitStep } from './ReviewSubmitStep.tsx'
import { UPDATE_STEPS, type RecordUpdate, type SavedUpdateStep, type UpdateDocument, type UpdateOptions, type UpdateStep } from './types.ts'
import {
  checkChoice,
  checkInformation,
  checkRequest,
  firstOpenStep,
  informationForm,
  informationValues,
  readUpdateStart,
  recordKey,
  recordsFor,
  requestForm,
  requestValues,
  same,
  uploadedCount,
  upt,
  wrongOnly,
  type Choice,
  type InformationForm,
  type RequestForm,
  type UpdatePageStart,
} from './updateForm.ts'
import { UpdateInformationStep } from './UpdateInformationStep.tsx'
import { fieldErrorsOf, updateProblem, type UpdateProblem } from './updateProblem.ts'
import '../../../medical-requests/create/CreateMedicalRequestPage.css'
import '../../../medical-requests/detail/actions/actions.css'
import '../../../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../../create/CreateMedicalRecordWizard.css'
import './RecordUpdateWizard.css'

type Opened = { key: number; start: UpdatePageStart; submitted: boolean }

function startHere(): UpdatePageStart {
  const route = readRoute()
  return readUpdateStart(route.kind === 'crew-record-update' ? route.id : null, window.location.search)
}

/**
 * `/crew-medical-records/updates/new` and `/updates/{id}` (crew-medical-records.md, E2): prepares a change to a crew
 * member's record, and shows it afterwards to its author and its approver. The server checks everything.
 */
export function RecordUpdateWizard({ services = apiRecordUpdateServices }: { services?: RecordUpdateServices }) {
  const [opened, setOpened] = useState<Opened>(() => ({ key: 0, start: startHere(), submitted: false }))
  useEffect(
    () =>
      onAddressChange(() => {
        // Back with unsaved changes hasn't happened yet: the app asks first.
        if (!hasLeaveGuard() && readRoute().kind === 'crew-record-update') {
          setOpened((current) => ({ key: current.key + 1, start: startHere(), submitted: false }))
        }
      }),
    [],
  )
  const reopen = (id: number, submitted: boolean) => setOpened((current) => ({ key: current.key + 1, start: { id }, submitted }))
  return <UpdatePage key={opened.key} opened={opened} services={services} onReopen={reopen} />
}

type Loaded = { options: UpdateOptions | null; update: RecordUpdate | null; medicalStatus: string | null; reopened: boolean }

async function load(start: UpdatePageStart, services: RecordUpdateServices, canStart: boolean, signal: AbortSignal): Promise<Loaded | null> {
  const { updates, preview } = services
  if (start.id !== null) {
    const update = await updates.get(start.id, signal)
    // The choices also name what the checks are about; a reader without them sees the codes' own names.
    const options = canStart && (update.canEdit || update.status === 'pending-approval') ? await updates.options(update.crew.crewId, signal) : null
    return { options, update, medicalStatus: update.crewStatus?.medicalStatus ?? null, reopened: false }
  }
  if (start.crewId === null) return null
  const options = await updates.options(start.crewId, signal)
  const update =
    options.draftId !== null
      ? await updates.get(options.draftId, signal)
      : start.fromId !== null
        ? await updates.start(start.crewId, { type: null, certificateId: null, entryId: null, reasonCode: null, fromUpdateId: start.fromId }, signal)
        : null
  const medicalStatus = update ? (update.crewStatus?.medicalStatus ?? null) : (await preview.get(start.crewId, 'certificates', signal)).crew.medicalStatus
  return { options, update, medicalStatus, reopened: options.draftId !== null }
}

function UpdatePage({ opened, services, onReopen }: { opened: Opened; services: RecordUpdateServices; onReopen: (id: number, submitted: boolean) => void }) {
  const { user } = useSession()
  const rights = recordRights(user.permissions)
  const loaded = useKept('update', (signal) => load(opened.start, services, rights.startUpdate, signal))
  // The last answer to a decision or a new review date.
  const [changed, setChanged] = useState<RecordUpdate | null>(null)
  const update = changed ?? loaded.value?.update ?? null
  const crewId = update?.crew.crewId ?? (opened.start.id === null ? opened.start.crewId : null)
  const files = useRecordFileViewer(crewId ?? 0, {
    file: (_crewId, file, disposition, signal) => (update ? services.updates.document(update.id, file.id, disposition, signal) : Promise.reject(new Error('No update is open.'))),
  })
  const viewFile = (document: UpdateDocument) => files.view({ source: 'Record', id: document.id, name: document.fileName })
  const title = update?.number ? upt('pageTitle', { number: update.number }) : upt('title')

  // The update's address, so a reload opens it again. Replaced, not added: Back leaves the page.
  const id = update?.id ?? null
  useEffect(() => {
    if (id !== null) window.history.replaceState(null, '', appPaths.crewRecordUpdate(id))
  }, [id])

  const body = () => {
    if (loaded.error) {
      return (
        <InfoCallout tone="danger" title={upt('loadFailed')}>
          <p>{loaded.error}</p>
          <button type="button" className="button button--small" onClick={loaded.retry}>
            {rt('retry')}
          </button>
        </InfoCallout>
      )
    }
    if (loaded.busy) return <p role="status">{upt('loading')}</p>
    if (!loaded.value) {
      return (
        <InfoCallout tone="info" title={upt('noCrew.title')}>
          <p>{upt('noCrew.text')}</p>
          <button type="button" className="button button--small" onClick={() => navigate(appPaths.crewRecords)}>
            {ht('title')}
          </button>
        </InfoCallout>
      )
    }
    const { options, medicalStatus, reopened } = loaded.value
    if (options && (update === null || update.canEdit)) {
      return (
        <Editor
          start={opened.start}
          initial={update}
          options={options}
          medicalStatus={medicalStatus}
          reopened={reopened}
          canCreateRecord={rights.create}
          services={services}
          onView={viewFile}
          onUpdate={setChanged}
          onReopen={onReopen}
        />
      )
    }
    return update && update.status !== 'draft' ? (
      <div className="create-request__card">
        {opened.submitted ? <Steps current={UPDATE_STEPS.length - 1} reached={UPDATE_STEPS.length - 1} /> : null}
        <CompleteStep
          // A decision changes what the page is about, so its message is read again.
          key={update.status}
          update={update}
          options={options?.form ?? null}
          service={services.updates}
          viewer={user.displayName}
          canSetReview={rights.edit}
          canStart={rights.startUpdate}
          announce={opened.submitted || update.status !== loaded.value.update?.status}
          onChanged={setChanged}
          onView={viewFile}
        />
      </div>
    ) : (
      <InfoCallout tone="info">
        <p>{upt('problems.gone')}</p>
      </InfoCallout>
    )
  }

  const canApprove = hasPermission(user.permissions, Permission.MedicalRequestsView) && update?.approval?.canDecide
  return (
    <div className="hub record-wizard">
      <PageHeader
        title={title}
        icon={<ClipboardPen size={24} aria-hidden="true" />}
        breadcrumbs={[
          { id: 'hub', label: ht('title'), href: appPaths.crewRecords },
          ...(canApprove ? [{ id: 'approvals', label: upt('approvalsCrumb'), href: appPaths.crewRecordApprovals }] : []),
          { id: 'update', label: title },
        ]}
        breadcrumbLabel={upt('breadcrumb')}
        onNavigate={navigate}
      />
      {body()}
      {files.error ? (
        <p className="hub__problem" role="alert">
          {files.error}
        </p>
      ) : null}
      {files.dialog}
    </div>
  )
}

function Steps({ current, reached, onSelect }: { current: number; reached: number; onSelect?: (index: number) => void }) {
  return (
    <div className="print-hidden">
      <Stepper label={upt('stepper')} steps={UPDATE_STEPS.map((id) => ({ id, label: upt(`steps.${id}`) }))} currentIndex={current} reachedIndex={reached} onStepSelect={onSelect} />
    </div>
  )
}

const savedFormat = new Intl.DateTimeFormat('en', { hour: 'numeric', minute: '2-digit' })

/** What the address asked for, as far as the record offers it. */
function choiceOf(start: UpdatePageStart, options: UpdateOptions): Choice {
  if (start.id !== null || start.type === null) return { type: '', record: '' }
  const record = start.certificateId ? recordKey('certificate', start.certificateId) : start.entryId ? recordKey('examination', start.entryId) : ''
  const offered = recordsFor(start.type, options).some((item) => recordKey(item.kind, item.id) === record)
  return { type: start.type, record: offered ? record : '' }
}

type EditorProps = {
  start: UpdatePageStart
  initial: RecordUpdate | null
  options: UpdateOptions
  medicalStatus: string | null
  /** The user asked for a new update, but had this draft. */
  reopened: boolean
  canCreateRecord: boolean
  services: RecordUpdateServices
  onView: (document: UpdateDocument) => void
  onUpdate: (update: RecordUpdate) => void
  onReopen: (id: number, submitted: boolean) => void
}

function Editor({ start, initial, options, medicalStatus, reopened: hadDraft, canCreateRecord, services, onView, onUpdate, onReopen }: EditorProps) {
  const today = localToday()
  const form: WizardOptions = options.form
  const { updates } = services
  const [firstChoice] = useState(() => choiceOf(start, options))
  const [choice, setChoice] = useState(firstChoice)
  const [update, setUpdate] = useState(initial)
  const [request, setRequest] = useState<RequestForm>(() => requestForm(initial))
  const [information, setInformation] = useState<InformationForm>(() => informationForm(initial))
  const [step, setStep] = useState(() => (initial ? UPDATE_STEPS.indexOf(firstOpenStep(initial, form, today)) : 0))
  const [reached, setReached] = useState(step)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [problem, setProblem] = useState<UpdateProblem | null>(null)
  const [reopened, setReopened] = useState(hadDraft)
  const [busy, setBusy] = useState<'saving' | 'submitting' | null>(null)
  const [savedAt, setSavedAt] = useState<Date | null>(null)
  const [confirmed, setConfirmed] = useState(false)
  const [discarding, setDiscarding] = useState(false)
  // The draft is deleted: there is nothing left to ask about.
  const [leaving, setLeaving] = useState(false)
  const attempt = useRef<string | null>(null)

  const id: UpdateStep = UPDATE_STEPS[step]
  const requestDirty = !same(request, requestForm(update))
  const informationDirty = update !== null && !same(information, informationForm(update))
  const dirty = !leaving && (requestDirty || informationDirty || (update === null && !same(choice, firstChoice)))
  const leaveDialog = useUnsavedChanges(dirty)

  useEffect(() => {
    if (leaving) navigate(appPaths.crewRecords)
  }, [leaving])

  // After the step changes, the keyboard goes to its heading, so screen readers announce it.
  const area = useRef<HTMLDivElement>(null)
  const shown = useRef(step)
  useEffect(() => {
    if (shown.current !== step) {
      shown.current = step
      area.current?.querySelector<HTMLElement>('[data-step-heading]')?.focus()
    }
  }, [step])
  // And to the first field to fix.
  useEffect(() => {
    if (hasErrors(errors)) area.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus()
  }, [errors, step])

  const show = (index: number) => {
    setStep(index)
    setReached((current) => Math.max(current, index))
  }
  /** The new version, with the forms it has just saved. */
  const absorb = (next: RecordUpdate, saved: SavedUpdateStep | null) => {
    setUpdate(next)
    onUpdate(next)
    if (saved === 'request') setRequest(requestForm(next))
    if (saved === 'information') setInformation(informationForm(next))
    if (saved) setSavedAt(new Date())
    // Anything new has to be looked at again.
    setConfirmed(false)
  }

  /** Starts the update; null when the user turned out to have a draft for this crew member already. */
  const begin = async (): Promise<RecordUpdate | null> => {
    const [kind, record] = choice.record.split(':')
    const started = await updates.start(options.crew.crewId, {
      type: choice.type,
      certificateId: kind === 'certificate' ? Number(record) : null,
      entryId: kind === 'examination' ? Number(record) : null,
      reasonCode: request.reasonCode,
      fromUpdateId: null,
    })
    setUpdate(started)
    onUpdate(started)
    setInformation(informationForm(started))
    if (started.type === choice.type && (choice.type === 'add' || recordKey(started.subject.kind, started.subject.id ?? 0) === choice.record)) return started
    setRequest(requestForm(started))
    setReopened(true)
    return null
  }

  /** Saves the step shown and any other with changes. `complete` refuses missing fields; Save as Draft doesn't. */
  const save = async (complete: boolean): Promise<boolean> => {
    const steps: SavedUpdateStep[] = []
    if (!update || id === 'request' || requestDirty) steps.push('request')
    if (update && (id === 'information' || informationDirty)) steps.push('information')
    for (const saving of steps) {
      const found = saving === 'request' ? checkRequest(request, today) : checkInformation(update!, information, form, today)
      const wrong = {
        ...(update ? {} : checkChoice(choice)),
        // Starting needs the reason, also for a draft.
        ...(complete ? found : { ...wrongOnly(found, saving === 'request' ? request : information), ...(update || saving !== 'request' || !found.reasonCode ? {} : { reasonCode: found.reasonCode }) }),
      }
      if (hasErrors(wrong)) {
        setErrors(wrong)
        setProblem({ kind: 'fields', text: upt('problems.fields') })
        setStep(UPDATE_STEPS.indexOf(saving))
        return false
      }
    }
    setBusy('saving')
    setProblem(null)
    setErrors({})
    let saving: SavedUpdateStep = 'request'
    try {
      let current = update ?? (await begin())
      if (!current) return false
      for (saving of steps) {
        current = await updates.saveStep(current.id, saving, current.version, saving === 'request' ? requestValues(request) : informationValues(current, information), complete)
        absorb(current, saving)
      }
      return true
    } catch (error) {
      const fields = fieldErrorsOf(error)
      if (fields) {
        setErrors(fields)
        setStep(UPDATE_STEPS.indexOf(saving))
      }
      setProblem(updateProblem(error))
      return false
    } finally {
      setBusy(null)
    }
  }

  const moveTo = async (index: number) => {
    if (index <= step) {
      setStep(index)
      setProblem(null)
      return
    }
    if ((id === 'request' || id === 'information' || requestDirty || informationDirty) && !(await save(true))) return
    show(index)
  }

  const change = async (work: (current: RecordUpdate) => Promise<RecordUpdate>) => {
    if (!update) return
    setBusy('saving')
    setProblem(null)
    try {
      absorb(await work(update), null)
      setSavedAt(new Date())
    } catch (error) {
      const found = updateProblem(error)
      if (found.kind === 'reload' || found.kind === 'dead') setProblem(found)
      throw error
    } finally {
      setBusy(null)
    }
  }

  const submit = async () => {
    if (!update) return
    setBusy('submitting')
    setProblem(null)
    // The same key until there is an answer, so a retry after a lost one never submits twice.
    attempt.current ??= crypto.randomUUID()
    try {
      const answer = await updates.submit(update.id, update.version, attempt.current)
      onReopen(answer.id, true)
    } catch (error) {
      if (error instanceof ApiProblem && error.kind !== 'unavailable') attempt.current = null
      setProblem(updateProblem(error))
      setBusy(null)
    }
  }

  const discard = async () => {
    if (!update) return
    setBusy('saving')
    try {
      await updates.discard(update.id)
      setLeaving(true)
    } catch (error) {
      setProblem(updateProblem(error))
      setBusy(null)
    }
    setDiscarding(false)
  }

  const waiting = busy !== null || leaving
  const failed = update !== null && update.validation?.result !== 'pass' && update.validation?.result !== 'warn'
  const missing = update !== null && uploadedCount(update) < update.requirements.length
  const blocked = (id === 'review' && failed) || (id === 'documents' && missing) || update?.stale === true
  const shownStep = () => {
    if (id === 'request' || !update) {
      return (
        <RequestDetailsStep
          options={options}
          update={update}
          medicalStatus={medicalStatus}
          choice={choice}
          form={request}
          errors={errors}
          today={today}
          disabled={waiting}
          canCreateRecord={canCreateRecord}
          onChoice={(next) => {
            setChoice(next)
            setErrors((current) => ({ ...current, type: undefined, record: undefined }))
          }}
          onChange={(patch) => {
            setRequest((current) => ({ ...current, ...patch }))
            setErrors((current) => ({ ...current, ...Object.fromEntries(Object.keys(patch).map((field) => [field, undefined])) }))
          }}
        />
      )
    }
    switch (id) {
      case 'information':
        return (
          <UpdateInformationStep
            update={update}
            options={form}
            form={information}
            errors={errors}
            today={today}
            disabled={waiting}
            unsaved={informationDirty}
            onChange={(field, value) => {
              setInformation((current) => ({ ...current, [field]: value }))
              setErrors((current) => (current[field] ? { ...current, [field]: undefined } : current))
            }}
          />
        )
      case 'documents':
        return <AttachDocumentsStep update={update} options={form} service={updates} busy={waiting} onWork={change} onView={onView} />
      default:
        return (
          <ReviewSubmitStep update={update} options={form} confirmed={confirmed} busy={waiting} onConfirm={setConfirmed} onStep={(next) => setStep(UPDATE_STEPS.indexOf(next))} />
        )
    }
  }

  const direct = update?.needsApproval === false
  return (
    <div className="create-request__card">
      <Steps current={step} reached={reached} onSelect={waiting ? undefined : (index) => void moveTo(index)} />
      {reopened ? (
        <InfoCallout tone="info">
          <p>{upt('reopened')}</p>
        </InfoCallout>
      ) : null}
      {problem ? (
        <div className="create-request__problem" role="alert">
          <CircleAlert size={18} aria-hidden="true" />
          <p>{problem.text}</p>
          {problem.kind === 'reload' && update ? (
            <button type="button" className="button button--small" onClick={() => onReopen(update.id, false)}>
              <RefreshCw size={14} aria-hidden="true" />
              {upt('problems.reload')}
            </button>
          ) : null}
        </div>
      ) : null}
      <div className="create-request__step" ref={area}>
        {shownStep()}
      </div>
      <WizardFooter
        cancel={{ label: upt('footer.close'), onClick: () => navigate(appPaths.crewRecords), disabled: waiting }}
        back={step === 0 ? undefined : { label: upt('footer.back'), icon: <ArrowLeft size={16} aria-hidden="true" />, onClick: () => setStep(step - 1), disabled: waiting }}
        secondary={
          id === 'review'
            ? undefined
            : {
                label: upt('footer.saveDraft'),
                icon: <Save size={16} aria-hidden="true" />,
                busy: busy === 'saving',
                busyLabel: upt('footer.saving'),
                disabled: waiting || (update !== null && !dirty),
                onClick: () => void save(false),
              }
        }
        primary={
          id === 'review'
            ? {
                label: upt(direct ? 'footer.apply' : 'footer.submit'),
                icon: <CheckCircle2 size={16} aria-hidden="true" />,
                busy: busy === 'submitting',
                busyLabel: upt('footer.submitting'),
                disabled: waiting || dirty || blocked || !confirmed,
                onClick: () => void submit(),
              }
            : { label: upt('footer.next'), icon: <ArrowRight size={16} aria-hidden="true" />, disabled: waiting || blocked, onClick: () => void moveTo(step + 1) }
        }
        status={
          blocked && (id === 'review' || id === 'documents') ? upt('footer.fixChecks') : savedAt ? upt('footer.savedAt', { time: savedFormat.format(savedAt) }) : update ? upt('footer.draft') : null
        }
      />
      {update ? (
        <button type="button" className="button button--small record-wizard__select-all" disabled={waiting} onClick={() => setDiscarding(true)}>
          <Trash2 size={14} aria-hidden="true" />
          {ct('discard.button')}
        </button>
      ) : null}
      {discarding && update ? (
        <Dialog
          title={ct('discard.title')}
          onClose={() => setDiscarding(false)}
          actions={
            <>
              <button type="button" className="button" onClick={() => setDiscarding(false)}>
                {ct('keep')}
              </button>
              <button type="button" className="button button--danger" disabled={waiting} onClick={() => void discard()}>
                {ct('discard.confirm')}
              </button>
            </>
          }
        >
          <p>{upt('discard.text', { name: update.crew.name })}</p>
        </Dialog>
      ) : null}
      {leaveDialog}
    </div>
  )
}
