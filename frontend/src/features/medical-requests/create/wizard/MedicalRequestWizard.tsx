import { useEffect, useMemo, useRef, useState } from 'react'
import { ArrowLeft, ArrowRight, CircleAlert, RotateCcw, Save, Send, X } from 'lucide-react'
import { Dialog } from '../../../../components/Dialog.tsx'
import { Stepper } from '../../../../components/wizard/Stepper.tsx'
import { WizardFooter } from '../../../../components/wizard/WizardFooter.tsx'
import { WizardProgress } from '../../../../components/wizard/WizardProgress.tsx'
import type { WizardAction, WizardStep } from '../../../../components/wizard/wizardTypes.ts'
import { t } from '../../../../i18n/i18n.ts'
import { appPaths, navigate } from '../../../../routes/appRoute.ts'
import type { FormPart } from './formModel.ts'
import { useDraftSaving, type SaveResult } from './useDraftSaving.ts'
import { useMedicalRequestForm } from './MedicalRequestFormContext.ts'
import type { MedicalRequestWizard as WizardState } from './useMedicalRequestWizard.ts'
import { stepFooter, wizardSteps } from './wizardConfig.ts'

type MedicalRequestWizardProps = {
  /** Which step is shown (held by the page, which also shows the step's rail panel). */
  wizard: WizardState
  /** Leaves the wizard (after confirming when there are unsaved changes). */
  onCancel: () => void
  /** The draft to reopen (from the address), or null for a new request. */
  initialDraftId: number | null
  /** False when the user's role can't create requests: the save actions are hidden. */
  canSave: boolean
  /** False when the user's role can't submit (medical-requests.submit): Submit Request is hidden, and Step 5 says why. */
  canSubmit: boolean
}

const timeFormat = new Intl.DateTimeFormat('en', { hour: 'numeric', minute: '2-digit' })

/** The index of the step that saves a part of the draft. */
function stepOf(part: FormPart): number {
  return wizardSteps.findIndex((step) => step.draftPart === part)
}

/**
 * The wizard card: stepper, progress line, problem banner, the current step and the footer. On a step that saves the
 * draft (Steps 1 to 3), Next saves first, checked as complete, and only moves on when that worked; Save as Draft
 * saves what there is. When the fields to fix are on another step, that step is shown.
 */
export function MedicalRequestWizard({ wizard, onCancel, initialDraftId, canSave, canSubmit }: MedicalRequestWizardProps) {
  const form = useMedicalRequestForm()
  // A reopened draft whose Step 2 or 3 is complete can go straight to it from the stepper (sections 11.9 and 12.9);
  // one whose Step 3 is complete opens on Step 4 (section 13.11). Reloading after a conflict stays on the step.
  const firstLoad = useRef(true)
  const drafts = useDraftSaving(initialDraftId, (view) => {
    const first = firstLoad.current
    firstLoad.current = false
    if (view.clinicScheduleComplete) {
      if (first) {
        wizard.open(stepOf('reviewAttach'))
      } else {
        wizard.reach(stepOf('reviewAttach'))
      }
    } else if (view.serviceCoverageComplete) {
      wizard.reach(stepOf('serviceCoverage'))
    }
  })
  const [confirmLeave, setConfirmLeave] = useState(false)
  const [preparing, setPreparing] = useState(false)
  const config = wizardSteps[wizard.currentIndex]
  const nextConfig = wizardSteps[wizard.currentIndex + 1]
  const StepComponent = config.component
  const allowed = canSave && drafts.problem?.kind !== 'forbidden'

  const steps = useMemo<WizardStep[]>(
    () =>
      wizardSteps.map((step) => ({
        id: step.id,
        label: t(`medicalRequests.create.steps.${step.textKey}.label`),
        description: t(`medicalRequests.create.steps.${step.textKey}.description`),
      })),
    [],
  )

  // After Next, Back or a stepper click, move focus to the new step's heading so screen readers announce it.
  const stepArea = useRef<HTMLDivElement>(null)
  const shownIndex = useRef(wizard.currentIndex)
  useEffect(() => {
    if (shownIndex.current !== wizard.currentIndex) {
      shownIndex.current = wizard.currentIndex
      stepArea.current?.querySelector<HTMLElement>('[data-step-heading]')?.focus()
    }
  }, [wizard.currentIndex])

  // The browser asks before closing or reloading the tab while there are unsaved changes.
  useEffect(() => {
    if (!form.dirty) {
      return
    }
    const warn = (event: BeforeUnloadEvent) => event.preventDefault()
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [form.dirty])

  /** Shows the step whose fields need fixing, when it isn't the current one. */
  const showFailedStep = (result: SaveResult) => {
    if (!result.saved && result.part !== null && result.part !== config.draftPart) {
      wizard.goTo(stepOf(result.part))
    }
  }

  const next = async () => {
    if (config.draftPart) {
      const result = await drafts.save(config.draftPart, 'advance')
      if (!result.saved) {
        showFailedStep(result)
        return
      }
    }
    if (nextConfig?.prepare) {
      setPreparing(true)
      try {
        await nextConfig.prepare(form)
      } finally {
        setPreparing(false)
      }
    }
    wizard.next()
  }

  const { submission } = form

  // Moving on waits for files still uploading on Step 4, and nothing moves while a submission runs.
  const busy = drafts.saving || drafts.loading || preparing || form.reviewAttach.uploading || submission.submitting

  /**
   * Submits, and on success replaces the address with the submitted page (section 14.15): the wizard and its form
   * go away with this page, and Back can't return to the editable draft.
   */
  const submit = async () => {
    const result = await submission.submit()
    if (result) {
      navigate(appPaths.submitted(result.id), { replace: true })
    }
  }

  /** Opens a step by id (Step 4's Edit links); only steps already reached. */
  const goToStep = (stepId: string) => {
    const index = wizardSteps.findIndex((step) => step.id === stepId)
    if (index >= 0 && !busy) {
      wizard.goTo(index)
    }
  }

  const draftPart = config.draftPart
  const footer = stepFooter(config, wizard.isFirst)
  const savePart = footer.saveDraftPart
  const saveAction: WizardAction | undefined =
    allowed && savePart
      ? {
          label: t('medicalRequests.create.actions.saveDraft'),
          busyLabel: t('medicalRequests.create.actions.saving'),
          onClick: () => void drafts.save(savePart, 'draft').then(showFailedStep),
          busy: drafts.saving,
          disabled: drafts.loading,
          icon: <Save size={16} aria-hidden="true" />,
        }
      : undefined
  const ready = form.reviewAttach.readiness?.ready === true
  const primaryAction: WizardAction | undefined = wizard.isLast
    ? allowed && canSubmit
      ? {
          label: t('medicalRequests.create.actions.submit'),
          busyLabel: t('medicalRequests.create.actions.submitting'),
          onClick: () => void submit(),
          busy: submission.submitting,
          // Enabled only when every readiness rule passes and the details are confirmed (section 14.2).
          disabled: busy || form.draft === null || !ready || !submission.attested || form.reviewAttach.checking,
          icon: <Send size={16} aria-hidden="true" />,
        }
      : undefined
    : {
        label: nextConfig
          ? t('medicalRequests.create.actions.nextTo', { step: t(`medicalRequests.create.steps.${nextConfig.textKey}.label`) })
          : t('medicalRequests.create.actions.next'),
        onClick: () => void next(),
        // Moving past a step that saves the draft needs the right to save.
        disabled: busy || (draftPart !== null && !allowed),
        icon: <ArrowRight size={16} aria-hidden="true" />,
      }

  const status = drafts.loading
    ? t('medicalRequests.create.status.loading')
    : form.dirty && form.draft
      ? t('medicalRequests.create.status.unsaved')
      : form.draft && drafts.savedAt
        ? t('medicalRequests.create.status.saved', { number: form.draft.requestNumber, time: timeFormat.format(drafts.savedAt) })
        : null

  return (
    <div className="create-request__card" aria-busy={drafts.loading || undefined}>
      <Stepper
        steps={steps}
        currentIndex={wizard.currentIndex}
        reachedIndex={wizard.reachedIndex}
        onStepSelect={busy ? undefined : wizard.goTo}
        label={t('medicalRequests.create.progressLabel')}
        stateText={(state) => t(`medicalRequests.create.stepState.${state}`)}
      />
      <WizardProgress
        current={wizard.currentIndex + 1}
        total={wizardSteps.length}
        format={(current, total) => t('medicalRequests.create.stepOf', { current, total })}
        detail={steps[wizard.currentIndex].label}
      />
      {drafts.reopenedFrom ? <p className="create-request__notice">{t('medicalRequests.create.reopenedFrom', { number: drafts.reopenedFrom })}</p> : null}
      {drafts.problem ? (
        <div className={`create-request__problem create-request__problem--${drafts.problem.kind}`} role="alert">
          <CircleAlert size={18} aria-hidden="true" />
          <p>{drafts.problem.message}</p>
          {drafts.problem.kind === 'stale-version' ? (
            <button type="button" className="button button--small" onClick={drafts.reload}>
              <RotateCcw size={14} aria-hidden="true" />
              {t('medicalRequests.create.actions.reload')}
            </button>
          ) : null}
          {drafts.problem.kind === 'fix-fields' || drafts.problem.kind === 'error' ? (
            <button type="button" className="create-request__problem-close" aria-label={t('medicalRequests.create.actions.dismiss')} onClick={drafts.dismissProblem}>
              <X size={14} aria-hidden="true" />
            </button>
          ) : null}
        </div>
      ) : null}
      {submission.problem?.kind === 'stale-version' ? (
        <div className="create-request__problem create-request__problem--stale-version" role="alert">
          <CircleAlert size={18} aria-hidden="true" />
          <p>{t('medicalRequests.create.submit.problems.staleVersion')}</p>
          <button
            type="button"
            className="button button--small"
            onClick={() => {
              submission.dismissProblem()
              drafts.reload()
            }}
          >
            <RotateCcw size={14} aria-hidden="true" />
            {t('medicalRequests.create.actions.reload')}
          </button>
        </div>
      ) : null}
      {form.lookups.error ? (
        <p className="create-request__notice" role="status">
          {t('medicalRequests.create.problems.lookupsFailed', { message: form.lookups.error })}
        </p>
      ) : null}
      <div ref={stepArea} className="create-request__step">
        <StepComponent goToStep={goToStep} currentStepId={config.id} />
      </div>
      <WizardFooter
        cancel={
          footer.cancel
            ? { label: t('medicalRequests.create.actions.cancel'), onClick: () => (form.dirty ? setConfirmLeave(true) : onCancel()) }
            : undefined
        }
        back={
          !footer.back
            ? undefined
            : { label: t('medicalRequests.create.actions.back'), onClick: wizard.back, disabled: busy, icon: <ArrowLeft size={16} aria-hidden="true" /> }
        }
        secondary={saveAction}
        primary={primaryAction}
        status={status}
      />
      {confirmLeave ? (
        <Dialog
          title={t('medicalRequests.create.leave.title')}
          onClose={() => setConfirmLeave(false)}
          actions={
            <>
              <button type="button" className="button" onClick={() => setConfirmLeave(false)}>
                {t('medicalRequests.create.actions.keepEditing')}
              </button>
              <button type="button" className="button button--danger" onClick={onCancel}>
                {t('medicalRequests.create.actions.discard')}
              </button>
            </>
          }
        >
          <p>{t('medicalRequests.create.leave.body')}</p>
        </Dialog>
      ) : null}
    </div>
  )
}
