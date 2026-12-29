import { ArrowLeft, ArrowRight, CheckCircle2, CircleAlert, FilePlus2, RefreshCw, Save, Trash2 } from 'lucide-react'
import { useEffect, useMemo, useRef, useState } from 'react'
import { useSession } from '../../../auth/sessionContext.ts'
import { Dialog } from '../../../components/Dialog.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../../components/layout/PageHeader.tsx'
import { Stepper } from '../../../components/wizard/Stepper.tsx'
import { WizardFooter } from '../../../components/wizard/WizardFooter.tsx'
import { WizardProgress } from '../../../components/wizard/WizardProgress.tsx'
import { appPaths, navigate, onAddressChange, readRoute } from '../../../routes/appRoute.ts'
import { hasLeaveGuard } from '../../../routes/leaveGuard.ts'
import { StepSection } from '../../medical-requests/create/steps/StepSection.tsx'
import { useMedicalRequestWizard } from '../../medical-requests/create/wizard/useMedicalRequestWizard.ts'
import { useUnsavedChanges } from '../../medical-requests/detail/actions/useUnsavedChanges.tsx'
import { ApiProblem } from '../../medical-requests/services/http.ts'
import { localToday } from '../../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import { ht, rt } from '../hub/recordsText.ts'
import { apiRecordWizardServices, type RecordWizardServices } from '../services/index.ts'
import { RecordCreatedDialog } from './RecordCreatedDialog.tsx'
import { certificateValues, EMPTY_CERTIFICATE, firstUnfinished, readWizardStart, stepsOf, type WizardStart } from './recordForm.ts'
import { canCreate, EMPTY_REVIEW, type ReviewValues } from './reviewForm.ts'
import type { OpenCertificate, StepProps } from './StepProps.ts'
import { AttachmentsValidationStep } from './steps/AttachmentsValidationStep.tsx'
import { CertificatesStep } from './steps/CertificatesStep.tsx'
import { CrewChoice, CrewInformationStep } from './steps/CrewInformationStep.tsx'
import { MedicalDetailsStep } from './steps/MedicalDetailsStep.tsx'
import { ReviewCreateStep } from './steps/ReviewCreateStep.tsx'
import type { DraftCertificate, RecordCreated, SavedStep, WizardStepId } from './types.ts'
import { problemOf, useRecordWizard, type WizardProblem } from './useRecordWizard.ts'
import { ct } from './wizardText.ts'
import '../../medical-requests/create/CreateMedicalRequestPage.css'
import '../../medical-requests/detail/actions/actions.css'
import '../../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import './CreateMedicalRecordWizard.css'

type CreateMedicalRecordWizardProps = { services?: RecordWizardServices }

/**
 * `/crew-medical-records/new` (crew-medical-records.md, Module C2): creates a crew member's medical record, updates it,
 * or adds certificates to it. `?draft=` reopens a draft; `?mode=` and `?crew=` start one. The server checks everything.
 */
export function CreateMedicalRecordWizard({ services = apiRecordWizardServices }: CreateMedicalRecordWizardProps) {
  const [opened, setOpened] = useState(() => ({ key: 0, start: readWizardStart(window.location.search) }))
  // Create Another Record, or Update Record from a linked request: the same page, afresh.
  useEffect(
    () =>
      onAddressChange(() => {
        // Back with unsaved changes hasn't happened yet: the app asks first.
        if (!hasLeaveGuard() && readRoute().kind === 'crew-record-new') {
          setOpened((current) => ({ key: current.key + 1, start: readWizardStart(window.location.search) }))
        }
      }),
    [],
  )
  return <Wizard key={opened.key} start={opened.start} services={services} />
}

const NEW_CERTIFICATE: OpenCertificate = { editing: null, values: EMPTY_CERTIFICATE }
const savedFormat = new Intl.DateTimeFormat('en', { hour: 'numeric', minute: '2-digit' })

/** What the certificate being changed holds on the server; gone when it was removed meanwhile. */
function savedCertificate(open: OpenCertificate, certificates: readonly DraftCertificate[]) {
  const saved = certificates.find((item) => item.id === open.editing?.id)
  return saved ? certificateValues(saved) : EMPTY_CERTIFICATE
}

type ProblemProps = { problem: WizardProblem; onReload: () => void; onDiscard: () => void; canDiscard: boolean }

/** What is wrong with the draft as a whole, with the way out of it. */
function Problem({ problem, onReload, onDiscard, canDiscard }: ProblemProps) {
  return (
    <div className="create-request__problem" role="alert">
      <CircleAlert size={18} aria-hidden="true" />
      <p>{problem.text}</p>
      {problem.kind === 'stale' ? (
        <button type="button" className="button button--small" onClick={onReload}>
          <RefreshCw size={14} aria-hidden="true" />
          {ct('problems.reload')}
        </button>
      ) : null}
      {problem.kind === 'outdated' && canDiscard ? (
        <button type="button" className="button button--small" onClick={onDiscard}>
          {ct('discard.button')}
        </button>
      ) : null}
      {problem.kind === 'no-record' ? (
        <button type="button" className="button button--small" onClick={() => navigate(appPaths.crewRecordNew())}>
          {ht('actions.create')}
        </button>
      ) : null}
    </div>
  )
}

function Wizard({ start, services }: { start: WizardStart; services: RecordWizardServices }) {
  const { user } = useSession()
  const today = localToday()
  const options = useKept('options', (signal) => services.drafts.options(signal))
  const [certificate, setCertificate] = useState<OpenCertificate>(NEW_CERTIFICATE)
  const [review, setReview] = useState<ReviewValues>(EMPTY_REVIEW)
  const [creating, setCreating] = useState(false)
  const [created, setCreated] = useState<RecordCreated | null>(null)
  const [discarding, setDiscarding] = useState(false)
  // The draft is deleted: there is nothing left to ask about.
  const [leaving, setLeaving] = useState(false)
  // Goes up when a refused creation says the checks changed.
  const [checkAgain, setCheckAgain] = useState(0)
  const attempt = useRef<string | null>(null)

  // Sized for the longest way; the draft's mode says how many there are.
  const steps = useMedicalRequestWizard(stepsOf('create').length)
  const first = useRef(true)
  const wizard = useRecordWizard(start, services, today, (view) => {
    const reached = firstUnfinished(view, today)
    // A reopened draft goes on where it stopped; one that is started shows its first step.
    if (first.current && start.draftId !== null) steps.open(reached)
    else steps.reach(reached)
    first.current = false
    setCertificate(NEW_CERTIFICATE)
  })
  const { draft, values, mode, busy } = wizard
  const stepIds = useMemo(() => stepsOf(mode), [mode])
  const step = stepIds[steps.currentIndex]
  const checks = draft !== null && (step === 'attachments' || step === 'review')
  const validation = useKept(checks ? `${draft.id}-${draft.version}-${checkAgain}` : 'none', (signal) =>
    checks ? services.validation.check(draft.id, signal) : Promise.resolve(null),
  )

  const typing = certificate.editing
    ? JSON.stringify(certificate.values) !== JSON.stringify(savedCertificate(certificate, draft?.certificates ?? []))
    : JSON.stringify(certificate.values) !== JSON.stringify(EMPTY_CERTIFICATE) || certificate.values.file !== null
  const leaveDialog = useUnsavedChanges(created === null && !leaving && (wizard.unsaved || typing || review.notes.trim() !== ''))
  const waiting = busy !== null || creating

  useEffect(() => {
    if (leaving) navigate(appPaths.crewRecords)
  }, [leaving])

  // After the step changes, the keyboard goes to its heading, so screen readers announce it.
  const area = useRef<HTMLDivElement>(null)
  const shown = useRef(steps.currentIndex)
  useEffect(() => {
    if (shown.current !== steps.currentIndex) {
      shown.current = steps.currentIndex
      area.current?.querySelector<HTMLElement>('[data-step-heading]')?.focus()
    }
  }, [steps.currentIndex])
  // And to the first field to fix.
  useEffect(() => {
    const field = Object.entries(wizard.errors).find(([, messages]) => messages?.length)?.[0]
    if (!field) return
    const element = document.getElementById(field) ?? area.current?.querySelector<HTMLElement>('[aria-invalid="true"]')
    const target = element?.matches('fieldset') ? element.querySelector<HTMLElement>('input') : element
    target?.focus()
  }, [wizard.errors, steps.currentIndex])

  const showStep = (id: SavedStep | null) => {
    if (id !== null) steps.goTo(stepIds.indexOf(id))
  }

  /** Moving on saves the step, and any other with changes; going back doesn't have to. */
  const moveTo = async (index: number) => {
    if (index <= steps.currentIndex) {
      steps.goTo(index)
      return
    }
    if (step === 'certificates' && typing) {
      wizard.setProblem({ kind: 'fields', text: ct('problems.certificateOpen') })
      return
    }
    const result = await wizard.save(step === 'review' ? null : step, true)
    if (!result.saved) showStep(result.fix)
    else if (index === steps.currentIndex + 1) steps.next()
    else steps.goTo(index)
  }

  const create = async () => {
    if (!draft) return
    setCreating(true)
    wizard.setProblem(null)
    // The same key until there is an answer, so a retry after a lost one never creates a second record.
    attempt.current ??= crypto.randomUUID()
    try {
      const answer = await services.drafts.create(
        draft.id,
        {
          version: draft.version,
          confirmed: review.confirmed,
          notes: review.notes.trim() || null,
          fulfilUpdateRequestId: review.fulfils === 'yes' && draft.updateRequest ? draft.updateRequest.id : null,
        },
        attempt.current,
      )
      setCreated(answer)
    } catch (error) {
      const code = error instanceof ApiProblem ? error.code : null
      if (error instanceof ApiProblem && error.kind !== 'unavailable') attempt.current = null
      if (code === 'validation-failed') {
        setCheckAgain((count) => count + 1)
        wizard.setProblem({ kind: 'error', text: ct('problems.validationFailed') })
      } else if (code === 'update-request-closed') {
        setReview((current) => ({ ...current, fulfils: null }))
        wizard.setProblem({ kind: 'stale', text: ct('problems.updateClosed') })
      } else {
        wizard.setProblem(problemOf(error))
      }
    } finally {
      setCreating(false)
    }
  }

  const failed = validation.value?.result === 'fail'
  const stepProps: StepProps | null = draft && values && options.value ? { wizard, draft, values, options: options.value, services, today } : null

  const body = () => {
    if (options.error) {
      return (
        <InfoCallout tone="danger">
          <p>{ct('problems.failed', { message: options.error })}</p>
          <button type="button" className="button button--small" onClick={options.retry}>
            {rt('retry')}
          </button>
        </InfoCallout>
      )
    }
    if (busy === 'loading' || !options.value) return <p role="status">{ct('loading')}</p>
    if (!stepProps) {
      // Nothing to choose when the address named a draft: the message above says why it didn't open.
      return start.draftId !== null && wizard.problem ? null : (
        <StepSection title={ct(mode === 'certificates' ? 'crew.uploadFor' : 'steps.crew')} description={ct('crew.chooseFirst')}>
          <CrewChoice drafts={services.drafts} disabled={waiting} onChoose={wizard.choose} />
        </StepSection>
      )
    }
    switch (step) {
      case 'crew':
        return <CrewInformationStep {...stepProps} />
      case 'details':
        return <MedicalDetailsStep {...stepProps} />
      case 'certificates':
        return <CertificatesStep {...stepProps} form={certificate} onForm={setCertificate} />
      case 'attachments':
        return <AttachmentsValidationStep {...stepProps} validation={validation} />
      case 'review':
        return <ReviewCreateStep {...stepProps} validation={validation} review={review} onReview={setReview} onStep={(id: WizardStepId) => steps.goTo(stepIds.indexOf(id))} />
    }
  }

  return (
    <div className="hub record-wizard">
      <PageHeader
        title={ct(`title.${mode}`)}
        icon={<FilePlus2 size={24} aria-hidden="true" />}
        breadcrumbs={[
          { id: 'hub', label: ht('title'), href: appPaths.crewRecords },
          { id: 'new', label: ct(`title.${mode}`) },
        ]}
        breadcrumbLabel={ct('breadcrumb')}
        onNavigate={navigate}
        actions={
          draft ? (
            <button type="button" className="button" disabled={waiting} onClick={() => setDiscarding(true)}>
              <Trash2 size={16} aria-hidden="true" />
              {ct('discard.button')}
            </button>
          ) : undefined
        }
      />
      <div className="create-request__card">
        <Stepper
          label={ct('stepper')}
          steps={stepIds.map((id) => ({ id, label: ct(`steps.${id}`) }))}
          currentIndex={steps.currentIndex}
          reachedIndex={steps.reachedIndex}
          onStepSelect={waiting ? undefined : (index) => void moveTo(index)}
        />
        <WizardProgress current={steps.currentIndex + 1} total={stepIds.length} detail={ct(`steps.${step}`)} />
        {wizard.problem ? <Problem problem={wizard.problem} onReload={wizard.reload} onDiscard={() => setDiscarding(true)} canDiscard={draft !== null} /> : null}
        <div className="create-request__step" ref={area}>
          {body()}
        </div>
        <WizardFooter
          cancel={{ label: ct('footer.close'), onClick: () => navigate(appPaths.crewRecords), disabled: waiting }}
          back={steps.isFirst ? undefined : { label: ct('footer.back'), icon: <ArrowLeft size={16} aria-hidden="true" />, onClick: steps.back, disabled: waiting }}
          secondary={
            draft && step !== 'review'
              ? {
                  label: ct('footer.saveDraft'),
                  icon: <Save size={16} aria-hidden="true" />,
                  busy: busy === 'saving',
                  busyLabel: ct('footer.saving'),
                  disabled: waiting,
                  onClick: () => void wizard.save(step, false).then((result) => showStep(result.fix)),
                }
              : undefined
          }
          primary={
            !stepProps
              ? undefined
              : step === 'review'
                ? {
                    label: ct(`footer.create.${mode}`),
                    icon: <CheckCircle2 size={16} aria-hidden="true" />,
                    busy: creating,
                    busyLabel: ct('footer.creating'),
                    disabled: waiting || wizard.unsaved || !canCreate(review, validation, stepProps.draft.updateRequest !== null),
                    onClick: () => void create(),
                  }
                : {
                    label: ct('footer.next'),
                    icon: <ArrowRight size={16} aria-hidden="true" />,
                    disabled: waiting || (step === 'attachments' && (validation.busy || validation.value === null || failed)),
                    onClick: () => void moveTo(steps.currentIndex + 1),
                  }
          }
          status={
            step === 'attachments' && failed
              ? ct('footer.fixChecks')
              : wizard.savedAt
                ? ct('footer.savedAt', { time: savedFormat.format(wizard.savedAt) })
                : draft
                  ? ct('footer.draft')
                  : null
          }
        />
      </div>
      {discarding && draft ? (
        <Dialog
          title={ct('discard.title')}
          onClose={() => setDiscarding(false)}
          actions={
            <>
              <button type="button" className="button" onClick={() => setDiscarding(false)}>
                {ct('keep')}
              </button>
              <button
                type="button"
                className="button button--danger"
                disabled={waiting}
                onClick={async () => {
                  const gone = await wizard.discard()
                  setDiscarding(false)
                  if (!gone) return
                  setCertificate(NEW_CERTIFICATE)
                  setReview(EMPTY_REVIEW)
                  setLeaving(true)
                }}
              >
                {ct('discard.confirm')}
              </button>
            </>
          }
        >
          <p>{ct('discard.text', { name: draft.crew.name })}</p>
        </Dialog>
      ) : null}
      {created && draft ? <RecordCreatedDialog created={created} draft={draft} createdBy={user.displayName} /> : null}
      {leaveDialog}
    </div>
  )
}
