import { ArrowLeft, ArrowRight, BellRing, CircleAlert, Download, FileBadge, FileCheck2, RefreshCw, Save, Send, Trash2 } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { hasPermission, Permission } from '../../../../auth/permissions.ts'
import { useSession } from '../../../../auth/sessionContext.ts'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { PageHeader } from '../../../../components/layout/PageHeader.tsx'
import { Stepper } from '../../../../components/wizard/Stepper.tsx'
import { WizardFooter } from '../../../../components/wizard/WizardFooter.tsx'
import { appPaths, navigate, onAddressChange, readRoute } from '../../../../routes/appRoute.ts'
import { hasLeaveGuard } from '../../../../routes/leaveGuard.ts'
import { saveBlob } from '../../../../utils/saveBlob.ts'
import { useUnsavedChanges } from '../../../medical-requests/detail/actions/useUnsavedChanges.tsx'
import { useKept } from '../../../medical-requests/tracking/hub/useKept.ts'
import type { FieldErrors } from '../../../medical-requests/types/medicalRequest.ts'
import { hasErrors } from '../../create/recordForm.ts'
import { recordRights } from '../../hub/recordRights.ts'
import { ht, rt } from '../../hub/recordsText.ts'
import { apiDeploymentClearancesService, type DeploymentClearancesService } from '../../services/deploymentClearances.ts'
import { ClearanceDetailsStep } from './ClearanceDetailsStep.tsx'
import { ClearanceDialog, type ClearanceDecision } from './ClearanceDialog.tsx'
import { checkStep, clearanceForm, clearanceValues, readReplaces, stepOf, stepOfStatus, withValidFrom, type ClearanceForm, type ClearancePageStart } from './clearanceForm.ts'
import { clearanceChecks } from './clearanceChecks.ts'
import { ClearancePreview } from './ClearancePreview.tsx'
import { clearanceFieldErrors, clearanceProblem, clt, type ClearanceProblem } from './clearanceText.ts'
import { CompleteStep } from './CompleteStep.tsx'
import { GenerateDocumentStep } from './GenerateDocumentStep.tsx'
import { loadClearance } from './loadClearance.ts'
import { formPreview, savedPreview } from './previewContent.ts'
import { ReviewReadinessStep } from './ReviewReadinessStep.tsx'
import { CLEARANCE_STEPS, type Clearance, type ClearanceReadiness, type ClearanceStep } from './types.ts'
import { ValidateApproveStep } from './ValidateApproveStep.tsx'
import '../../../medical-requests/create/CreateMedicalRequestPage.css'
import '../../../medical-requests/tracking/hub/TeamRequestsHubPage.css'
import '../../create/CreateMedicalRecordWizard.css'
import '../../hub/CrewMedicalRecordsPage.css'
import '../recordUpdate/RecordUpdateWizard.css'
import './deploymentClearance.css'

function startHere(): ClearancePageStart | null {
  const route = readRoute()
  if (route.kind === 'crew-clearance') return { id: route.id }
  return route.kind === 'crew-clearance-new' ? { crewId: route.crewId, replacesId: readReplaces(window.location.search) } : null
}

/**
 * `/crew-medical-records/{crewId}/clearance/new` and `/clearances/{id}` (E6): prepares a deployment clearance, and takes
 * it through its officer's decision to an issued document. Every step is the server's to allow.
 */
export function DeploymentClearanceWizard({ service = apiDeploymentClearancesService }: { service?: DeploymentClearancesService }) {
  const [opened, setOpened] = useState(() => ({ key: 0, start: startHere() }))
  useEffect(
    () =>
      onAddressChange(() => {
        // Back with unsaved changes hasn't happened yet: the app asks first.
        const start = hasLeaveGuard() ? null : startHere()
        if (start) setOpened((current) => ({ key: current.key + 1, start }))
      }),
    [],
  )
  return opened.start ? (
    <ClearancePage key={opened.key} start={opened.start} service={service} onReload={(id) => setOpened((current) => ({ key: current.key + 1, start: { id } }))} />
  ) : null
}

/** The clearance's address, so a reload opens it again. Replaced, not added: Back leaves the page. */
function useOwnAddress(id: number | null) {
  useEffect(() => {
    if (id !== null) window.history.replaceState(null, '', appPaths.crewClearance(id))
  }, [id])
}

type ClearancePageProps = { start: ClearancePageStart; service: DeploymentClearancesService; onReload: (id: number) => void }

function ClearancePage({ start, service, onReload }: ClearancePageProps) {
  const { user } = useSession()
  const loaded = useKept('clearance', (signal) => loadClearance(start, service, signal))
  const [changed, setChanged] = useState<Clearance | null>(null)
  const clearance = changed ?? loaded.value?.clearance ?? null
  const options = loaded.value?.options ?? null

  useOwnAddress(clearance?.id ?? null)

  const title = clearance?.number ? clt('pageTitle', { number: clearance.number }) : clt(clearance && clearance.status !== 'draft' ? 'oneTitle' : 'title')
  const fromApprovals = clearance?.actions.decide === true && hasPermission(user.permissions, Permission.MedicalRequestsView)
  return (
    <div className="hub record-wizard">
      <PageHeader
        title={title}
        icon={<FileBadge size={24} aria-hidden="true" />}
        breadcrumbs={[
          { id: 'hub', label: ht('title'), href: appPaths.crewRecords },
          ...(fromApprovals ? [{ id: 'approvals', label: clt('approvalsCrumb'), href: appPaths.crewRecordApprovals }] : []),
          { id: 'clearance', label: title },
        ]}
        breadcrumbLabel={clt('breadcrumb')}
        onNavigate={navigate}
      />
      {loaded.error ? (
        <InfoCallout tone="danger" title={clt('loadFailed')}>
          <p>{loaded.error}</p>
          <button type="button" className="button button--small" onClick={loaded.retry}>
            {rt('retry')}
          </button>
        </InfoCallout>
      ) : !loaded.value ? (
        <p role="status">{clt('loading')}</p>
      ) : options && (clearance === null || clearance.actions.edit) ? (
        <ClearanceEditor
          options={options}
          initial={clearance}
          reopened={loaded.value.reopened}
          replacesId={'id' in start ? null : start.replacesId}
          service={service}
          onChanged={setChanged}
          onReload={onReload}
        />
      ) : clearance ? (
        <SavedClearance clearance={clearance} canCreate={recordRights(user.permissions).createClearance} changed={changed !== null} service={service} onChanged={setChanged} onReload={onReload} />
      ) : null}
    </div>
  )
}

function Steps({ current, reached = current, onSelect }: { current: ClearanceStep; reached?: ClearanceStep; onSelect?: (step: ClearanceStep) => void }) {
  return (
    <div className="print-hidden">
      <Stepper
        label={clt('stepper')}
        steps={CLEARANCE_STEPS.map((id) => ({ id, label: clt(`steps.${id}`) }))}
        currentIndex={CLEARANCE_STEPS.indexOf(current)}
        reachedIndex={CLEARANCE_STEPS.indexOf(reached)}
        onStepSelect={onSelect ? (index) => onSelect(CLEARANCE_STEPS[index]) : undefined}
      />
    </div>
  )
}

function Problem({ problem, onReload }: { problem: ClearanceProblem | null; onReload?: () => void }) {
  return problem ? (
    <div className="create-request__problem" role="alert">
      <CircleAlert size={18} aria-hidden="true" />
      <p>{problem.text}</p>
      {problem.kind === 'reload' && onReload ? (
        <button type="button" className="button button--small" onClick={onReload}>
          <RefreshCw size={14} aria-hidden="true" />
          {clt('problems.reload')}
        </button>
      ) : null}
    </div>
  ) : null
}

const savedFormat = new Intl.DateTimeFormat('en', { hour: 'numeric', minute: '2-digit' })
/** The steps a draft can be on. */
const EDITED = ['readiness', 'details', 'approve'] as const
type EditedStep = (typeof EDITED)[number]

/** The first step of a draft with something to fill in or fix. */
function firstOpen(options: ClearanceReadiness, clearance: Clearance | null, form: ClearanceForm): EditedStep {
  if (!clearance || !options.readiness.ready || hasErrors(checkStep('readiness', form, options))) return 'readiness'
  return hasErrors(checkStep('details', form, options)) ? 'details' : 'approve'
}

type ClearanceEditorProps = {
  options: ClearanceReadiness
  initial: Clearance | null
  reopened: boolean
  /** The issued clearance that a new one takes the place of. */
  replacesId: number | null
  service: DeploymentClearancesService
  onChanged: (clearance: Clearance) => void
  onReload: (id: number) => void
}

export function ClearanceEditor({ options, initial, reopened, replacesId, service, onChanged, onReload }: ClearanceEditorProps) {
  const [clearance, setClearance] = useState(initial)
  const [form, setForm] = useState(() => clearanceForm(options, initial))
  const [saved, setSaved] = useState(form)
  const [step, setStep] = useState<EditedStep>(() => firstOpen(options, initial, form))
  const [reached, setReached] = useState<EditedStep>(step)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [problem, setProblem] = useState<ClearanceProblem | null>(null)
  const [busy, setBusy] = useState<'saving' | 'submitting' | null>(null)
  const [savedAt, setSavedAt] = useState<Date | null>(null)
  const [discarding, setDiscarding] = useState(false)

  useOwnAddress(clearance?.id ?? null)
  const dirty = (Object.keys(form) as (keyof ClearanceForm)[]).some((field) => form[field] !== saved[field])
  const leaveDialog = useUnsavedChanges(dirty)
  const waiting = busy !== null
  const { crew } = options
  // Nothing can be started for someone who isn't ready, or beside another open clearance.
  const blocked = !options.readiness.ready || (clearance === null && options.open !== null)

  const area = useRef<HTMLDivElement>(null)
  const shown = useRef(step)
  useEffect(() => {
    if (shown.current !== step) {
      shown.current = step
      area.current?.querySelector<HTMLElement>('[data-step-heading]')?.focus()
    }
  }, [step])
  useEffect(() => {
    if (hasErrors(errors)) area.current?.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus()
  }, [errors, step])

  const show = (next: EditedStep) => {
    setStep(next)
    setReached((current) => (EDITED.indexOf(next) > EDITED.indexOf(current) ? next : current))
  }
  const change = (next: ClearanceForm, fields: string[]) => {
    setForm(next)
    setErrors((current) => ({ ...current, ...Object.fromEntries(fields.map((field) => [field, undefined])) }))
  }
  const patch = (values: Partial<ClearanceForm>) => change({ ...form, ...values }, Object.keys(values))

  const fail = (error: unknown) => {
    const fields = clearanceFieldErrors(error)
    if (fields) {
      setErrors(fields)
      setStep(stepOf(fields) as EditedStep)
    }
    setProblem(clearanceProblem(error))
  }
  /** `through`: the steps up to this one have to be complete; null saves what is there. */
  const save = async (through: 'readiness' | 'details' | null): Promise<boolean> => {
    for (const checked of ['readiness', 'details'] as const) {
      const wrong = through && EDITED.indexOf(checked) <= EDITED.indexOf(through) ? checkStep(checked, form, options) : {}
      if (hasErrors(wrong)) {
        setErrors(wrong)
        setProblem({ kind: 'fields', text: clt('problems.fields') })
        setStep(checked)
        return false
      }
    }
    setBusy('saving')
    setProblem(null)
    setErrors({})
    try {
      const next = clearance
        ? await service.save(clearance.id, clearanceValues(form, { version: clearance.version }))
        : await service.start(crew.crewId, clearanceValues(form, { replacesId }))
      const kept = clearanceForm(options, next)
      setClearance(next)
      setForm(kept)
      setSaved(kept)
      setSavedAt(new Date())
      return true
    } catch (error) {
      fail(error)
      return false
    } finally {
      setBusy(null)
    }
  }
  const moveTo = async (next: EditedStep) => {
    if (EDITED.indexOf(next) <= EDITED.indexOf(step)) {
      setStep(next)
      setProblem(null)
      return
    }
    // The checks are the server's answer to what is saved.
    if (await save(next === 'approve' ? 'details' : 'readiness')) show(next)
  }
  const submit = async () => {
    if (!clearance) return
    setBusy('submitting')
    setProblem(null)
    try {
      onChanged(await service.submit(clearance.id, clearance.version))
    } catch (error) {
      fail(error)
      setBusy(null)
    }
  }

  const incomplete = step === 'approve' && (!clearance || clearanceChecks(clearance).some((item) => item.status === 'failed'))
  return (
    <div className="clearance__layout">
      <div className="create-request__card">
        <Steps current={step} reached={reached} onSelect={waiting ? undefined : (next) => void moveTo(next as EditedStep)} />
        {reopened ? (
          <InfoCallout tone="info">
            <p>{clt('open.reopened')}</p>
          </InfoCallout>
        ) : null}
        {replacesId || clearance?.replacesId ? (
          <InfoCallout tone="info">
            <p>{clt('complete.replacesNow')}</p>
          </InfoCallout>
        ) : null}
        <Problem problem={problem} onReload={clearance ? () => onReload(clearance.id) : undefined} />
        <div className="create-request__step" ref={area}>
          {step === 'readiness' || !clearance ? (
            <ReviewReadinessStep options={options} clearance={clearance} form={form} errors={errors} disabled={waiting} onChange={patch} />
          ) : step === 'details' ? (
            <ClearanceDetailsStep
              options={options}
              form={form}
              errors={errors}
              disabled={waiting}
              onChange={patch}
              onValidFrom={(validFrom) => change(withValidFrom(form, validFrom, options), ['validFrom', 'validUntil'])}
            />
          ) : (
            <ValidateApproveStep clearance={clearance} />
          )}
        </div>
        <WizardFooter
          cancel={{ label: clt('footer.close'), onClick: () => navigate(appPaths.crewRecordInList(crew.crewId, crew.employeeNumber)), disabled: waiting }}
          back={
            step === 'readiness'
              ? undefined
              : { label: clt('footer.back'), icon: <ArrowLeft size={16} aria-hidden="true" />, onClick: () => void moveTo(EDITED[EDITED.indexOf(step) - 1]), disabled: waiting }
          }
          secondary={
            step === 'approve' || blocked
              ? undefined
              : {
                  label: clt('footer.saveDraft'),
                  icon: <Save size={16} aria-hidden="true" />,
                  busy: busy === 'saving',
                  busyLabel: clt('footer.saving'),
                  disabled: waiting || (clearance !== null && !dirty),
                  onClick: () => void save(null),
                }
          }
          primary={
            step === 'approve'
              ? {
                  label: clt('footer.submit'),
                  icon: <Send size={16} aria-hidden="true" />,
                  busy: busy === 'submitting',
                  busyLabel: clt('footer.submitting'),
                  disabled: waiting || dirty || incomplete,
                  onClick: () => void submit(),
                }
              : {
                  label: clt('footer.next'),
                  icon: <ArrowRight size={16} aria-hidden="true" />,
                  disabled: waiting || blocked,
                  onClick: () => void moveTo(step === 'readiness' ? 'details' : 'approve'),
                }
          }
          status={savedAt ? clt('footer.savedAt', { time: savedFormat.format(savedAt) }) : clearance ? clt('footer.draft') : null}
        />
        {clearance ? (
          <button type="button" className="button button--small record-wizard__select-all" disabled={waiting} onClick={() => setDiscarding(true)}>
            <Trash2 size={14} aria-hidden="true" />
            {clt('actions.withdraw')}
          </button>
        ) : null}
        {discarding && clearance ? <ClearanceDialog decision="withdraw" clearance={clearance} service={service} onClose={() => setDiscarding(false)} onDone={onChanged} /> : null}
        {leaveDialog}
      </div>
      {/* "Cleared for deployment" is never shown for someone who can't be. */}
      {options.readiness.ready ? <ClearancePreview content={formPreview(options, form, clearance)} /> : null}
    </div>
  )
}

type SavedClearanceProps = {
  clearance: Clearance
  canCreate: boolean
  /** The user has just changed it, so the page goes to what came of it. */
  changed: boolean
  service: DeploymentClearancesService
  onChanged: (clearance: Clearance) => void
  onReload: (id: number) => void
}

/** A clearance after it was sent: for its author, its officer and whoever may read or revoke it. */
export function SavedClearance({ clearance, canCreate, changed, service, onChanged, onReload }: SavedClearanceProps) {
  const [deciding, setDeciding] = useState<ClearanceDecision | null>(null)
  const [busy, setBusy] = useState<'issue' | 'notify' | 'download' | null>(null)
  const [problem, setProblem] = useState<ClearanceProblem | null>(null)
  const [note, setNote] = useState<string | null>(null)
  const { id, status, actions, crew } = clearance
  const step = stepOfStatus(clearance)
  // Ended without a document: there are no steps left, and nothing to preview.
  const neverIssued = status === 'rejected' || status === 'withdrawn'
  const closed = neverIssued || status === 'revoked'

  const result = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (!changed) return
    result.current?.focus({ preventScroll: true })
    window.scrollTo({ top: 0 })
  }, [changed, status])

  const run = async (what: NonNullable<typeof busy>, work: () => Promise<void>) => {
    setBusy(what)
    setProblem(null)
    setNote(null)
    try {
      await work()
    } catch (error) {
      setProblem(clearanceProblem(error))
    }
    setBusy(null)
  }
  const issue = () => run('issue', async () => onChanged(await service.issue(id, clearance.version)))
  const notify = () =>
    run('notify', async () => {
      const count = await service.notify(id)
      setNote(clt('complete.toldCount', { count }))
      onChanged(await service.get(id))
    })
  const download = () =>
    run('download', async () => {
      const { blob, fileName } = await service.pdf(id, clearance.number ?? '')
      saveBlob(blob, fileName)
      setNote(clt('actions.downloaded', { name: fileName }))
    })
  const decide = (decision: ClearanceDecision) => (
    <button type="button" className={`button${decision === 'approve' ? ' button--primary' : ''}`} disabled={busy !== null} onClick={() => setDeciding(decision)}>
      {clt(`actions.${decision}`)}
    </button>
  )

  return (
    <div className="clearance__layout">
      <div className="create-request__card">
        {neverIssued ? null : <Steps current={step} />}
        <Problem problem={problem} onReload={() => onReload(id)} />
        <div className="create-request__step record-update__outcome" ref={result} tabIndex={-1}>
          {step === 'approve' ? (
            <ValidateApproveStep clearance={clearance} />
          ) : step === 'document' ? (
            <GenerateDocumentStep clearance={clearance} />
          ) : (
            <CompleteStep clearance={clearance} justIssued={changed} />
          )}
        </div>
        <div role="status">{note ? <p className="hub__note">{note}</p> : null}</div>
        {actions.download ? <p className="hub__muted">{clt('actions.printHint')}</p> : null}
        <div className="record-wizard__buttons print-hidden">
          <button type="button" className="button" onClick={() => navigate(appPaths.crewRecordInList(crew.crewId, crew.employeeNumber))}>
            <ArrowLeft size={16} aria-hidden="true" />
            {clt('actions.back')}
          </button>
          {/* Who still has to decide rejects it instead, with a reason. */}
          {actions.withdraw && !actions.decide ? decide('withdraw') : null}
          {actions.revoke ? decide('revoke') : null}
          {actions.replace ? (
            <button type="button" className="button" onClick={() => navigate(appPaths.crewClearanceNew(crew.crewId, id))}>
              {clt('actions.replace')}
            </button>
          ) : null}
          {closed && canCreate ? (
            <button type="button" className="button" onClick={() => navigate(appPaths.crewClearanceNew(crew.crewId))}>
              {clt('actions.again')}
            </button>
          ) : null}
          {actions.notify ? (
            <button type="button" className="button" disabled={busy !== null} aria-busy={busy === 'notify' || undefined} onClick={() => void notify()}>
              <BellRing size={16} aria-hidden="true" />
              {clt('actions.notify')}
            </button>
          ) : null}
          {actions.decide ? (
            <>
              {decide('reject')}
              {/* The server refuses it anyway while the crew member isn't ready. */}
              {clearance.readiness?.ready === false ? null : decide('approve')}
            </>
          ) : null}
          {actions.issue ? (
            <button type="button" className="button button--primary" disabled={busy !== null || clearance.readiness?.ready === false} aria-busy={busy === 'issue' || undefined} onClick={() => void issue()}>
              <FileCheck2 size={16} aria-hidden="true" />
              {clt(busy === 'issue' ? 'actions.issuing' : 'actions.issue')}
            </button>
          ) : null}
          {actions.download ? (
            <button type="button" className="button button--primary" disabled={busy !== null} aria-busy={busy === 'download' || undefined} onClick={() => void download()}>
              <Download size={16} aria-hidden="true" />
              {clt(busy === 'download' ? 'actions.downloading' : 'actions.download')}
            </button>
          ) : null}
        </div>
        {deciding ? (
          <ClearanceDialog
            decision={deciding}
            clearance={clearance}
            service={service}
            onClose={() => setDeciding(null)}
            onDone={(next) => {
              setDeciding(null)
              setNote(null)
              onChanged(next)
            }}
          />
        ) : null}
      </div>
      {neverIssued ? null : <ClearancePreview content={savedPreview(clearance)} />}
    </div>
  )
}
