import { useEffect, useMemo, useRef, useState } from 'react'
import { ArrowLeft, ArrowRight, CircleAlert, RotateCcw, Save, Send, X } from 'lucide-react'
import { Dialog } from '../../../../components/Dialog.tsx'
import { Stepper } from '../../../../components/wizard/Stepper.tsx'
import { WizardFooter } from '../../../../components/wizard/WizardFooter.tsx'
import { WizardProgress } from '../../../../components/wizard/WizardProgress.tsx'
import type { WizardAction, WizardStep } from '../../../../components/wizard/wizardTypes.ts'
import { t } from '../../../../i18n/i18n.ts'
import { useDraftSaving } from './useDraftSaving.ts'
import { useMedicalRequestForm } from './MedicalRequestFormContext.ts'
import { useMedicalRequestWizard } from './useMedicalRequestWizard.ts'
import { wizardSteps } from './wizardConfig.ts'

type MedicalRequestWizardProps = {
  /** Leaves the wizard (after confirming when there are unsaved changes). */
  onCancel: () => void
  /** The draft to reopen (from the address), or null for a new request. */
  initialDraftId: number | null
  /** False when the user's role can't create requests: the save actions are hidden. */
  canSave: boolean
}

const timeFormat = new Intl.DateTimeFormat('en', { hour: 'numeric', minute: '2-digit' })

/**
 * The wizard card: stepper, progress line, problem banner, the current step and the footer. On a step that saves the
 * draft (Step 1), Next saves first and only moves on when that worked.
 */
export function MedicalRequestWizard({ onCancel, initialDraftId, canSave }: MedicalRequestWizardProps) {
  const form = useMedicalRequestForm()
  const wizard = useMedicalRequestWizard(wizardSteps.length)
  const drafts = useDraftSaving(initialDraftId)
  const [confirmLeave, setConfirmLeave] = useState(false)
  const config = wizardSteps[wizard.currentIndex]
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

  const next = async () => {
    if (config.savesDraft && !(await drafts.save())) {
      return
    }
    wizard.next()
  }

  const busy = drafts.saving || drafts.loading
  const saveAction: WizardAction | undefined =
    allowed && config.savesDraft
      ? {
          label: t('medicalRequests.create.actions.saveDraft'),
          busyLabel: t('medicalRequests.create.actions.saving'),
          onClick: () => void drafts.save(),
          busy: drafts.saving,
          disabled: drafts.loading,
          icon: <Save size={16} aria-hidden="true" />,
        }
      : undefined
  const primaryAction: WizardAction = wizard.isLast
    ? { label: t('medicalRequests.create.actions.submit'), onClick: () => undefined, disabled: true, icon: <Send size={16} aria-hidden="true" /> }
    : {
        label: t('medicalRequests.create.actions.next'),
        onClick: () => void next(),
        // Moving past Step 1 needs a saved draft, so it needs the right to save.
        disabled: busy || (config.savesDraft && !allowed),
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
      {form.lookups.error ? (
        <p className="create-request__notice" role="status">
          {t('medicalRequests.create.problems.lookupsFailed', { message: form.lookups.error })}
        </p>
      ) : null}
      <div ref={stepArea} className="create-request__step">
        <StepComponent />
      </div>
      <WizardFooter
        cancel={{ label: t('medicalRequests.create.actions.cancel'), onClick: () => (form.dirty ? setConfirmLeave(true) : onCancel()) }}
        back={
          wizard.isFirst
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
