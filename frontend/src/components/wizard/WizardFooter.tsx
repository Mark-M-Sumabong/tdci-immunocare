import type { ReactNode } from 'react'
import { LoaderCircle } from 'lucide-react'
import type { WizardAction } from './wizardTypes.ts'
import './wizard.css'

type WizardFooterProps = {
  /** The main action on the right, e.g. Next or Submit; omit when the user may not take it (the step explains why). */
  primary?: WizardAction
  /** A second action next to it, e.g. Save as Draft. */
  secondary?: WizardAction
  /** Back to the previous step; omit on the first step. */
  back?: WizardAction
  /** Leaves the wizard, on the far left. */
  cancel?: WizardAction
  /** A short status line, e.g. "Draft saved at 10:42". Announced politely when it changes. */
  status?: ReactNode
}

/**
 * The action bar under a wizard step. Buttons never submit a surrounding form by themselves (type="button"): the
 * caller decides what each one does. While an action is busy its button shows a spinner, and every button is disabled
 * so the user can't start two saves at once.
 */
export function WizardFooter({ primary, secondary, back, cancel, status }: WizardFooterProps) {
  const anyBusy = [primary, secondary, back, cancel].some((action) => action?.busy)

  return (
    <div className="wizard-footer">
      <div className="wizard-footer__start">
        {cancel ? <FooterButton action={cancel} variant="plain" locked={anyBusy} /> : null}
        {back ? <FooterButton action={back} variant="default" locked={anyBusy} /> : null}
      </div>
      <p className="wizard-footer__status" role="status" aria-live="polite">
        {status}
      </p>
      <div className="wizard-footer__end">
        {secondary ? <FooterButton action={secondary} variant="default" locked={anyBusy} /> : null}
        {primary ? <FooterButton action={primary} variant="primary" locked={anyBusy} /> : null}
      </div>
    </div>
  )
}

function FooterButton({ action, variant, locked }: { action: WizardAction; variant: 'primary' | 'default' | 'plain'; locked: boolean }) {
  const className = variant === 'primary' ? 'button button--primary' : variant === 'plain' ? 'button wizard-footer__plain' : 'button'
  return (
    <button
      type="button"
      className={className}
      onClick={action.onClick}
      disabled={action.disabled || locked}
      aria-busy={action.busy || undefined}
    >
      {action.busy ? <LoaderCircle className="wizard-footer__spinner" size={16} aria-hidden="true" /> : action.icon}
      {action.busy && action.busyLabel ? action.busyLabel : action.label}
    </button>
  )
}
