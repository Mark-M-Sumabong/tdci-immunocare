import { useState } from 'react'
import { ArrowUpRight, CheckCheck, ClipboardCheck, MessageSquarePlus, TriangleAlert } from 'lucide-react'
import { Panel } from '../../../../../components/Panel.tsx'
import { StatusBadge } from '../../../../../components/feedback/StatusBadge.tsx'
import { KeyValueList } from '../../../../../components/layout/KeyValueCard.tsx'
import type { RequestDetail } from '../../../types/requestDetail.ts'
import { ReasonDialog } from '../../ReasonDialog.tsx'
import { ConfirmCommandDialog } from '../ConfirmCommandDialog.tsx'
import { classifyActionProblem } from '../actionProblems.ts'
import { at } from '../actionText.ts'
import type { ChangeRequestService } from '../changeRequestService.ts'
import type { ChangeReason, ChangeRequest, ChangeRequestChange, Escalation } from '../types.ts'
import { ActivityCard, ImpactCard, RecipientsCard, WorkflowCard } from './EscalationCards.tsx'
import { PRIORITY_TONES, delayText, levelName } from './escalationForm.ts'

/** What a recipient did, for the page's banner. */
export type EscalationDone = 'escalationAcknowledged' | 'noteAdded' | 'escalationResolved' | 'escalatedFurther'

type EscalationCommand = 'acknowledge' | 'add-note' | 'resolve' | 'escalate-further'

const DONE: Record<EscalationCommand, EscalationDone> = {
  acknowledge: 'escalationAcknowledged',
  'add-note': 'noteAdded',
  resolve: 'escalationResolved',
  'escalate-further': 'escalatedFurther',
}

const ICONS: Record<EscalationCommand, typeof ClipboardCheck> = {
  acknowledge: ClipboardCheck,
  'add-note': MessageSquarePlus,
  resolve: CheckCheck,
  'escalate-further': ArrowUpRight,
}

type EscalationViewProps = {
  detail: RequestDetail
  changeRequest: ChangeRequest
  escalation: Escalation
  reasons: readonly ChangeReason[]
  service: ChangeRequestService
  onDone: (what: EscalationDone) => void
  onChanged: () => void
}

/** A submitted escalation, for its author, its recipients and those copied in. The server says who may do what. */
export function EscalationView({ detail, changeRequest, escalation, reasons, service, onDone, onChanged }: EscalationViewProps) {
  const [command, setCommand] = useState<EscalationCommand | null>(null)
  const { allowedActions } = changeRequest
  const commands = (Object.keys(DONE) as EscalationCommand[]).filter((candidate) => allowedActions.includes(candidate))
  return (
    <>
      <RecipientsCard recipient={escalation.recipient} cc={escalation.cc} dueAt={escalation.dueAt} overdue={escalation.overdue} submitted>
        {commands.length > 0 ? (
          <div className="approval-progress__decide print-hidden" role="group" aria-label={at('escalate.actions.label')}>
            <p>{at('escalate.actions.yours')}</p>
            {commands.map((candidate, index) => {
              const Icon = ICONS[candidate]
              return (
                <button key={candidate} type="button" className={`button${index === 0 ? ' button--primary' : ''}`} onClick={() => setCommand(candidate)}>
                  <Icon size={16} aria-hidden="true" />
                  {at(`escalate.actions.${candidate}.button`)}
                </button>
              )
            })}
          </div>
        ) : null}
      </RecipientsCard>

      <Panel title={at('escalate.details.title')} icon={<TriangleAlert size={18} aria-hidden="true" />}>
        <KeyValueList
          rows={[
            { id: 'level', label: at('escalate.details.level'), value: levelName(escalation.level, escalation.recipient.label) },
            {
              id: 'priority',
              label: at('escalate.details.priority'),
              value: <StatusBadge label={at(`escalate.priorities.${escalation.priority}`)} tone={PRIORITY_TONES[escalation.priority]} />,
            },
            { id: 'reason', label: at('escalate.details.reason'), value: reasons.find((reason) => reason.code === changeRequest.reasonCode)?.name },
            ...(escalation.impact ? [{ id: 'impact', label: at('escalate.details.slaImpact'), value: delayText(escalation.impact) }] : []),
            { id: 'summary', label: at('escalate.details.summary'), value: changeRequest.reasonText },
          ]}
        />
      </Panel>

      <ActivityCard events={escalation.events} />
      <WorkflowCard milestones={detail.milestones} change={changeRequest} />
      {escalation.impact ? <ImpactCard impact={escalation.impact} /> : null}

      {command ? (
        <EscalationCommandDialog
          command={command}
          changeRequest={changeRequest}
          nextLevel={escalation.nextLevel}
          service={service}
          onClose={() => setCommand(null)}
          onDone={() => {
            setCommand(null)
            onDone(DONE[command])
          }}
          onChanged={onChanged}
        />
      ) : null}
    </>
  )
}

type EscalationCommandDialogProps = {
  command: EscalationCommand
  changeRequest: Pick<ChangeRequest, 'id' | 'version'>
  nextLevel: number | null
  service: ChangeRequestService
  onClose: () => void
  onDone: () => void
  onChanged: () => void
}

function EscalationCommandDialog({ command, changeRequest: { id, version }, nextLevel, service, onClose, onDone, onChanged }: EscalationCommandDialogProps) {
  if (command === 'acknowledge') {
    return (
      <ConfirmCommandDialog
        texts="escalate.actions.acknowledge"
        send={(key) => service.acknowledgeEscalation(id, version, key)}
        onClose={onClose}
        onDone={onDone}
        onChanged={onChanged}
      />
    )
  }
  const send = (text: string | null, key: string): Promise<ChangeRequestChange> => {
    switch (command) {
      case 'add-note':
        return service.addEscalationNote(id, { version, text }, key)
      case 'resolve':
        return service.resolveEscalation(id, { version, summary: text }, key)
      case 'escalate-further':
        return service.escalateFurther(id, { version, note: text }, key)
    }
  }
  const text = (key: string) => at(`escalate.actions.${command}.${key}`, { level: nextLevel })
  return (
    <ReasonDialog<ChangeRequestChange>
      title={text('title')}
      description={<p>{text('text')}</p>}
      submitLabel={text('submit')}
      busyLabel={text('busy')}
      text={{
        label: text('field'),
        field: command === 'add-note' ? 'text' : command === 'resolve' ? 'summary' : 'note',
        required: command !== 'escalate-further',
        missing: command === 'escalate-further' ? undefined : text('missing'),
      }}
      submit={(values, key) => send(values.text, key)}
      classify={classifyActionProblem}
      onClose={onClose}
      onDone={onDone}
      onChanged={onChanged}
    />
  )
}
