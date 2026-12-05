import { useEffect, useRef } from 'react'
import { ArrowLeft, ArrowRight, Save, Send } from 'lucide-react'
import { Stepper } from '../../../../components/wizard/Stepper.tsx'
import { WizardFooter } from '../../../../components/wizard/WizardFooter.tsx'
import { WizardProgress } from '../../../../components/wizard/WizardProgress.tsx'
import { useMedicalRequestWizard } from './useMedicalRequestWizard.ts'
import { wizardSteps } from './wizardConfig.ts'

type MedicalRequestWizardProps = {
  onCancel: () => void
}

/**
 * The wizard card: stepper, progress line, the current step and the footer. Everything comes from wizardSteps.
 * Module 5 moves freely between the placeholder steps; Module 6 makes Next save and validate Step 1 first, and wires
 * Save as Draft.
 */
export function MedicalRequestWizard({ onCancel }: MedicalRequestWizardProps) {
  const wizard = useMedicalRequestWizard(wizardSteps.length)
  const step = wizardSteps[wizard.currentIndex]
  const StepComponent = step.component

  // After Next, Back or a stepper click, move focus to the new step's heading so screen readers announce it.
  const stepArea = useRef<HTMLDivElement>(null)
  const shownIndex = useRef(wizard.currentIndex)
  useEffect(() => {
    if (shownIndex.current !== wizard.currentIndex) {
      shownIndex.current = wizard.currentIndex
      stepArea.current?.querySelector<HTMLElement>('[data-step-heading]')?.focus()
    }
  }, [wizard.currentIndex])

  return (
    <div className="create-request__card">
      <Stepper
        steps={wizardSteps}
        currentIndex={wizard.currentIndex}
        reachedIndex={wizard.reachedIndex}
        onStepSelect={wizard.goTo}
        label="Request progress"
      />
      <WizardProgress current={wizard.currentIndex + 1} total={wizardSteps.length} detail={step.label} />
      <div ref={stepArea} className="create-request__step">
        <StepComponent />
      </div>
      <WizardFooter
        cancel={{ label: 'Cancel', onClick: onCancel }}
        back={wizard.isFirst ? undefined : { label: 'Back', onClick: wizard.back, icon: <ArrowLeft size={16} aria-hidden="true" /> }}
        // Saving drafts arrives with the Step 1 form (Module 6).
        secondary={{ label: 'Save as Draft', onClick: () => undefined, disabled: true, icon: <Save size={16} aria-hidden="true" /> }}
        primary={
          wizard.isLast
            ? { label: 'Submit Request', onClick: () => undefined, disabled: true, icon: <Send size={16} aria-hidden="true" /> }
            : { label: 'Next', onClick: wizard.next, icon: <ArrowRight size={16} aria-hidden="true" /> }
        }
      />
    </div>
  )
}
