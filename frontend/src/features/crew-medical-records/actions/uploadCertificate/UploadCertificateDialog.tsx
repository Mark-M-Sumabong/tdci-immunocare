import { ArrowLeft, ArrowRight, CheckCircle2, CircleAlert, RefreshCw, Save } from 'lucide-react'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { Dialog } from '../../../../components/Dialog.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { Stepper } from '../../../../components/wizard/Stepper.tsx'
import { appPaths, navigate } from '../../../../routes/appRoute.ts'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import { checkFile, UPLOAD_ERROR_CODES } from '../../../medical-requests/create/steps/ReviewAttachStep/reviewAttachSchema.ts'
import { useUnsavedChanges } from '../../../medical-requests/detail/actions/useUnsavedChanges.tsx'
import { ApiProblem } from '../../../medical-requests/services/http.ts'
import { localToday } from '../../../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../../../medical-requests/tracking/hub/useKept.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { certificateValues, EMPTY_CERTIFICATE, hasErrors, isUntouched, type CertificateValues } from '../../create/recordForm.ts'
import { canCreate, EMPTY_REVIEW, type ReviewValues } from '../../create/reviewForm.ts'
import { CrewChoice } from '../../create/steps/CrewInformationStep.tsx'
import type { RecordCreated, RecordDraft } from '../../create/types.ts'
import { problemOf, useRecordWizard } from '../../create/useRecordWizard.ts'
import { ct, fileErrorText } from '../../create/wizardText.ts'
import { rt } from '../../hub/recordsText.ts'
import { apiRecordWizardServices, type RecordWizardServices } from '../../services/index.ts'
import { CertificateDetailsStep } from './CertificateDetailsStep.tsx'
import { CompleteStep } from './CompleteStep.tsx'
import { SelectFileStep, type PickedFile } from './SelectFileStep.tsx'
import { checkUpload, fileFormat, needsWizard, UPLOAD_STEPS, ut } from './uploadForm.ts'
import { ValidationComplianceStep } from './ValidationComplianceStep.tsx'
import '../../../medical-requests/create/CreateMedicalRequestPage.css'
import '../../../medical-requests/detail/actions/actions.css'
import '../../create/CreateMedicalRecordWizard.css'
import './UploadCertificateDialog.css'

type UploadCertificateDialogProps = {
  /** Null: the dialog asks first. */
  crewId: number | null
  /** Whether the user may also close an open update request with the upload. */
  canEdit: boolean
  /** A certificate was added: whatever shows the record is out of date. */
  onSaved: () => void
  /** `note` says what became of the upload, when there is something to say. */
  onClose: (note: string | null) => void
  onView: (crew: RecordDraft['crew']) => void
  services?: RecordWizardServices
}

/**
 * Upload Certificate (crew-medical-records.md, E1): one certificate and its file, checked and added to a crew member's
 * record. It is the wizard's certificate draft in four short steps; the server checks everything.
 */
export function UploadCertificateDialog({ crewId, services = apiRecordWizardServices, ...rest }: UploadCertificateDialogProps) {
  const [round, setRound] = useState({ key: 0, crewId })
  return <Upload key={round.key} {...rest} services={services} crewId={round.crewId} onAnother={(id) => setRound((current) => ({ key: current.key + 1, crewId: id }))} />
}

const [FILE, DETAILS, VALIDATION, COMPLETE] = [0, 1, 2, 3]

function Upload({ crewId, canEdit, services, onSaved, onClose, onView, onAnother }: Required<UploadCertificateDialogProps> & { onAnother: (crewId: number) => void }) {
  const today = localToday()
  const options = useKept('options', (signal) => services.drafts.options(signal))
  const [step, setStep] = useState(FILE)
  const [values, setValues] = useState<CertificateValues>(EMPTY_CERTIFICATE)
  const [picked, setPicked] = useState<PickedFile | null>(null)
  // Whether the server has the chosen file already.
  const [fileSent, setFileSent] = useState(false)
  const [checkingFile, setCheckingFile] = useState(false)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [review, setReview] = useState<ReviewValues>(EMPTY_REVIEW)
  const [checkAgain, setCheckAgain] = useState(0)
  const [completing, setCompleting] = useState(false)
  const [created, setCreated] = useState<RecordCreated | null>(null)
  const [leaving, setLeaving] = useState(false)
  const attempt = useRef<string | null>(null)

  const wizard = useRecordWizard(
    { draftId: null, mode: 'certificates', crewId, entryId: null },
    services,
    today,
    (view) => {
      // A draft saved earlier goes on with its certificate.
      const saved = view.certificates[0]
      setValues(saved ? certificateValues(saved) : EMPTY_CERTIFICATE)
      setPicked(null)
      setFileSent(false)
      setErrors({})
      setReview(EMPTY_REVIEW)
      setStep(saved?.file ? DETAILS : FILE)
    },
    false,
  )
  const { draft, busy, problem } = wizard
  const saved = draft?.certificates[0] ?? null
  const several = draft !== null && needsWizard(draft)
  const checks = draft !== null && step >= VALIDATION
  const validation = useKept(checks ? `${draft.id}-${draft.version}-${checkAgain}` : 'none', (signal) =>
    checks ? services.validation.check(draft.id, signal) : Promise.resolve(null),
  )

  const baseline = saved ? certificateValues(saved) : EMPTY_CERTIFICATE
  const unsaved = (picked !== null && !fileSent) || JSON.stringify(values) !== JSON.stringify(baseline)
  const dirty = created === null && unsaved
  const leaveDialog = useUnsavedChanges(dirty)
  const waiting = busy !== null || completing || checkingFile
  const asksUpdate = canEdit && draft !== null && draft.updateRequest !== null

  const url = picked?.url
  useEffect(
    () => () => {
      if (url) URL.revokeObjectURL(url)
    },
    [url],
  )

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
  }, [errors])

  const take = async (file: File) => {
    const refused = checkFile(file)
    setCheckingFile(true)
    // A file that can't be read is refused as well.
    const format = refused ? null : await fileFormat(file).catch(() => null)
    setCheckingFile(false)
    if (!format) {
      setErrors({ file: [refused ? fileErrorText(refused) : ut('errors.content')] })
      return
    }
    setErrors({})
    setPicked({ file, format, url: URL.createObjectURL(file) })
    setFileSent(false)
  }

  /** Sends the certificate with its file. Nothing is sent when the draft has it all already. */
  const save = async (complete: boolean): Promise<boolean> => {
    const type = options.value?.certificateTypes.find((item) => item.code === values.typeCode)
    const wrong = checkUpload(values, type, today, picked !== null || Boolean(saved?.file), complete)
    setErrors(wrong)
    if (hasErrors(wrong)) {
      if (wrong.file) setStep(FILE)
      return false
    }
    if (!unsaved) return true
    // Only what this type has: a value left from another type would be refused.
    const input = { ...values, outcome: type?.needsOutcome ? values.outcome : '', file: fileSent ? null : (picked?.file ?? null) }
    try {
      await wizard.change(async (current) => {
        const next = await (saved ? services.certificates.change(current.id, saved.id, saved.version, input) : services.certificates.add(current.id, input))
        setValues(certificateValues(next.certificates[0]))
        setFileSent(true)
        return next
      })
      return true
    } catch (error) {
      const fields = error instanceof ApiProblem ? error.fieldErrors : {}
      const aboutFile = error instanceof ApiProblem && UPLOAD_ERROR_CODES.some((code) => code === error.code)
      if (aboutFile || fields.file?.length) {
        setErrors({ file: [fileErrorText(error)] })
        setStep(FILE)
      } else if (Object.keys(fields).some((field) => field in EMPTY_CERTIFICATE)) {
        setErrors(fields)
      } else {
        wizard.setProblem(problemOf(error))
      }
      return false
    }
  }

  const complete = async () => {
    if (!draft) return
    setCompleting(true)
    wizard.setProblem(null)
    // The same key until there is an answer, so a retry after a lost one never adds it twice.
    attempt.current ??= crypto.randomUUID()
    try {
      const answer = await services.drafts.create(
        draft.id,
        {
          version: draft.version,
          confirmed: review.confirmed,
          notes: null,
          fulfilUpdateRequestId: asksUpdate && review.fulfils === 'yes' && draft.updateRequest ? draft.updateRequest.id : null,
        },
        attempt.current,
      )
      setCreated(answer)
      setStep(COMPLETE)
      onSaved()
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
      setCompleting(false)
    }
  }

  const saveDraft = async () => {
    if (draft && (await save(false))) onClose(ut('draftSaved', { name: draft.crew.name }))
  }

  /** Cancel and Escape. What was entered, or saved in this visit, is asked about; a draft with nothing in it just goes. */
  const close = () => {
    if (waiting) return
    if (created) onClose(ut('saved'))
    else if (dirty || (saved && wizard.savedAt)) setLeaving(true)
    else {
      // Left behind, it would only open again as empty as it is.
      if (draft && wizard.values && isUntouched(draft, wizard.values)) void services.drafts.discard(draft.id).catch(() => undefined)
      onClose(null)
    }
  }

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
    if (!draft) {
      return (
        <StepSection title={ct('crew.uploadFor')} description={ct('crew.chooseFirst')}>
          <CrewChoice drafts={services.drafts} disabled={waiting} onChoose={wizard.choose} />
        </StepSection>
      )
    }
    if (several) {
      return (
        <InfoCallout tone="warning">
          <p>{ut('several', { name: draft.crew.name })}</p>
          <button type="button" className="button button--small" onClick={() => navigate(appPaths.crewRecordNew({ draftId: draft.id }))}>
            {ut('openDraft')}
          </button>
        </InfoCallout>
      )
    }
    const file = saved?.file ?? null
    if (created) return <CompleteStep created={created} draft={draft} validation={validation.value} />
    if (step === FILE) return <SelectFileStep picked={picked} stored={file} checking={checkingFile} disabled={waiting} error={errors.file?.[0]} onFile={(chosen) => void take(chosen)} />
    if (step === DETAILS) {
      return (
        <CertificateDetailsStep
          picked={picked}
          stored={file}
          savedAt={fileSent ? wizard.savedAt : null}
          values={values}
          errors={errors}
          options={options.value}
          today={today}
          onChange={(next, changed) => {
            setValues(next)
            if (errors[changed]) setErrors({ ...errors, [changed]: undefined })
          }}
        />
      )
    }
    return <ValidationComplianceStep draft={draft} options={options.value} validation={validation} review={review} asksUpdate={asksUpdate} onReview={setReview} />
  }

  const button = (key: string, onClick: () => void, icon: ReactNode, primary = false, disabled = false) => (
    <button type="button" className={`button${primary ? ' button--primary' : ''}`} disabled={waiting || disabled} onClick={onClick}>
      {icon}
      {ut(`buttons.${key}`)}
    </button>
  )
  const usable = draft !== null && options.value !== null && busy !== 'loading' && !several
  const actions = created && draft ? (
    <>
      {button('another', () => onAnother(draft.crew.crewId), null)}
      {button('view', () => onView(draft.crew), null)}
      {button('done', close, null, true)}
    </>
  ) : (
    <>
      <span role="status" className="field__hint">
        {busy === 'saving' || completing ? ut('buttons.busy') : ''}
      </span>
      {button('cancel', close, null)}
      {usable && step > FILE ? button('back', () => setStep(step - 1), <ArrowLeft size={16} aria-hidden="true" />) : null}
      {usable && step > FILE ? button('saveDraft', () => void saveDraft(), <Save size={16} aria-hidden="true" />) : null}
      {!usable
        ? null
        : step === FILE
          ? button('next', () => setStep(DETAILS), <ArrowRight size={16} aria-hidden="true" />, true, picked === null && !saved?.file)
          : step === DETAILS
            ? button('validate', () => void save(true).then((done) => (done ? setStep(VALIDATION) : undefined)), <ArrowRight size={16} aria-hidden="true" />, true)
            : button('complete', () => void complete(), <CheckCircle2 size={16} aria-hidden="true" />, true, !canCreate(review, validation, asksUpdate))}
    </>
  )

  return (
    <>
      <Dialog title={ut('title')} size="wide" onClose={close} actions={actions}>
        <div className="upload-certificate" ref={area}>
          <Stepper
            label={ut('stepper')}
            steps={UPLOAD_STEPS.map((id) => ({ id, label: ut(`steps.${id}`) }))}
            currentIndex={step}
            onStepSelect={waiting || created ? undefined : setStep}
          />
          {draft ? <p className="hub__muted">{ut('crew', { name: draft.crew.name, id: draft.crew.employeeNumber })}</p> : null}
          {problem ? (
            <div className="create-request__problem" role="alert">
              <CircleAlert size={18} aria-hidden="true" />
              <p>{problem.text}</p>
              {problem.kind === 'stale' ? (
                <button type="button" className="button button--small" onClick={wizard.reload}>
                  <RefreshCw size={14} aria-hidden="true" />
                  {ct('problems.reload')}
                </button>
              ) : null}
            </div>
          ) : null}
          {body()}
        </div>
      </Dialog>
      {leaving ? (
        <Dialog
          title={ut('leave.title')}
          onClose={() => setLeaving(false)}
          actions={
            <>
              <button type="button" className="button" disabled={waiting} onClick={() => setLeaving(false)}>
                {ut('leave.stay')}
              </button>
              {saved ? (
                <button type="button" className="button" disabled={waiting} onClick={() => onClose(null)}>
                  {ut('leave.keep')}
                </button>
              ) : null}
              <button
                type="button"
                className="button button--danger"
                disabled={waiting}
                onClick={async () => {
                  const gone = await wizard.discard()
                  setLeaving(false)
                  if (gone) onClose(null)
                }}
              >
                {ut('leave.discard')}
              </button>
            </>
          }
        >
          <p>{ut(saved ? 'leave.saved' : 'leave.unsaved')}</p>
        </Dialog>
      ) : null}
      {leaveDialog}
    </>
  )
}
