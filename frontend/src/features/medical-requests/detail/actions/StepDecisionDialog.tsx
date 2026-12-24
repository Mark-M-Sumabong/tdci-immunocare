import type { AcknowledgementSource, ApprovalProgressData, ApprovalStep, ChangeReason, ChangeRequestChange, StepDecision } from './types.ts'
import { ReasonDialog } from '../ReasonDialog.tsx'
import { classifyActionProblem } from './actionProblems.ts'
import { at } from './actionText.ts'
import type { ChangeRequestService } from './changeRequestService.ts'

const SOURCES: readonly AcknowledgementSource[] = ['Email', 'Phone', 'InPerson']

type StepDecisionDialogProps = {
  decision: StepDecision
  approval: Pick<ApprovalProgressData, 'instanceId' | 'version'>
  step: Pick<ApprovalStep, 'level'>
  /** The rejection reasons, for Reject. */
  reasons: readonly ChangeReason[]
  service: ChangeRequestService
  onClose: () => void
  onDecided: (decision: StepDecision) => void
  /** Someone else decided or changed it meanwhile: the page loads again; the dialog stays open with a message. */
  onChanged: () => void
}

/** Approve (optional note), Reject (a reason; a note for "Other") or Acknowledge (how the clinic confirmed). */
export function StepDecisionDialog({ decision, approval, step, reasons, service, onClose, onDecided, onChanged }: StepDecisionDialogProps) {
  const text = (key: string) => at(`decide.${decision}.${key}`, { level: step.level })
  const send = (choice: string | null, note: string | null, key: string): Promise<ChangeRequestChange> => {
    const { instanceId, version } = approval
    switch (decision) {
      case 'approve':
        return service.approve(instanceId, step.level, { version, note }, key)
      case 'reject':
        return service.reject(instanceId, step.level, { version, reasonCode: choice, note }, key)
      case 'acknowledge':
        return service.acknowledge(
          instanceId,
          step.level,
          { version, source: SOURCES.find((source) => source === choice) ?? null, contactId: null, note },
          key,
        )
    }
  }
  return (
    <ReasonDialog<ChangeRequestChange>
      title={text('title')}
      description={<p>{text('description')}</p>}
      submitLabel={text('submit')}
      busyLabel={text('busy')}
      tone={decision === 'reject' ? 'danger' : undefined}
      choice={
        decision === 'reject'
          ? {
              kind: 'select',
              label: text('reason'),
              field: 'reasonCode',
              placeholder: text('reasonPlaceholder'),
              options: reasons.map((reason) => ({ value: reason.code, label: reason.name, requiresText: reason.requiresNote })),
            }
          : decision === 'acknowledge'
            ? {
                kind: 'pills',
                label: text('source'),
                field: 'source',
                options: SOURCES.map((source) => ({ value: source, label: at(`decide.acknowledge.sources.${source}`) })),
              }
            : undefined
      }
      text={{ label: text('note'), field: 'note' }}
      submit={(values, key) => send(values.choice, values.text, key)}
      classify={classifyActionProblem}
      onClose={onClose}
      onDone={() => onDecided(decision)}
      onChanged={onChanged}
    />
  )
}
