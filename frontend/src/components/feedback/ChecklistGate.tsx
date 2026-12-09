import { useId, type ReactNode } from 'react'
import { StatusChecklist, type StatusChecklistItem } from '../StatusChecklist.tsx'
import './ChecklistGate.css'

/** One requirement. Every visible text comes from the caller (translated). */
export type GateRequirement = {
  /** Unique within the list (React key). */
  id: string
  label: string
  met: boolean
  /** A second line, e.g. why it isn't met. */
  detail?: string
  /** Something that fixes a missing requirement, e.g. an "Upload" button. Shown only while it isn't met. */
  fix?: ReactNode
}

type ChecklistGateProps = {
  requirements: readonly GateRequirement[]
  /** What screen readers hear after each label, e.g. { met: 'met', missing: 'missing' }; the icons are decoration. */
  statusText: { met: string; missing: string }
  /** The line under the list: e.g. "All requirements are met." / "2 requirements are missing." */
  summary: (missing: number) => string
  /** Names the list for screen readers, e.g. "Required final documents". */
  label: string
  /**
   * The gated control, e.g. the dialog's submit button: give it `disabled={!ready}` and
   * `aria-describedby={describedBy}`, so a blocked button says why. Leave it out when the control lives elsewhere
   * (e.g. a FormDialog's own submit button): then pass `summaryId` and point the control at it.
   */
  children?: (ready: boolean, describedBy: string) => ReactNode
  /** The summary's id, for a gated control rendered elsewhere; generated when left out. */
  summaryId?: string
  className?: string
}

/**
 * A list of requirements, each met or missing, with optional fix actions, that keeps a submit control blocked until
 * every requirement is met (e.g. Finalize & Release's required documents). The state is shown by icon and colour and
 * read out as text; the summary is a polite live region, so a requirement met in place is announced. Knows nothing
 * about what is required.
 */
export function ChecklistGate({ requirements, statusText, summary, label, children, summaryId: givenId, className }: ChecklistGateProps) {
  const generatedId = useId()
  const summaryId = givenId ?? generatedId
  const missing = requirements.filter((requirement) => !requirement.met).length
  const items: StatusChecklistItem[] = requirements.map((requirement) => ({
    id: requirement.id,
    label: requirement.label,
    status: requirement.met ? 'passed' : 'failed',
    detail: requirement.detail,
    action: requirement.met ? undefined : requirement.fix,
  }))

  return (
    <div className={`checklist-gate${className ? ` ${className}` : ''}`}>
      <StatusChecklist items={items} statusText={{ passed: statusText.met, failed: statusText.missing }} label={label} />
      <p id={summaryId} className={`checklist-gate__summary checklist-gate__summary--${missing === 0 ? 'ready' : 'blocked'}`} aria-live="polite">
        {summary(missing)}
      </p>
      {children?.(missing === 0, summaryId)}
    </div>
  )
}
