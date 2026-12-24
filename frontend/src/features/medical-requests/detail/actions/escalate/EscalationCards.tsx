import type { ReactNode } from 'react'
import { AlertTriangle, BellRing, Gauge, MessageSquareText, Route } from 'lucide-react'
import { Panel } from '../../../../../components/Panel.tsx'
import { StatusBadge } from '../../../../../components/feedback/StatusBadge.tsx'
import { VerticalTimeline } from '../../../../../components/feedback/VerticalTimeline.tsx'
import { KeyValueList } from '../../../../../components/layout/KeyValueCard.tsx'
import { formatDate, formatMoment } from '../../../create/format.ts'
import type { DetailMilestone } from '../../../types/requestDetail.ts'
import { at } from '../actionText.ts'
import type { ChangeRequest, EscalationEvent, EscalationImpact, EscalationParty } from '../types.ts'
import { delayText, personState, riskText, workflowItems } from './escalationForm.ts'

// The cards the Escalate form and a submitted escalation share.

/** From the request's approval to the escalation's end. */
export function WorkflowCard({ milestones, change }: { milestones: readonly DetailMilestone[]; change: ChangeRequest | null }) {
  const state = (key: string) => at(`escalate.workflow.states.${key}`)
  return (
    <Panel title={at('escalate.workflow.title')} icon={<Route size={18} aria-hidden="true" />}>
      <VerticalTimeline
        items={workflowItems(milestones, change)}
        label={at('escalate.workflow.title')}
        stateText={{ completed: state('completed'), current: state('current'), upcoming: state('upcoming'), stopped: state('stopped') }}
      />
    </Panel>
  )
}

/** The original against the projected completion, the delay, and what may go wrong. */
export function ImpactCard({ impact }: { impact: EscalationImpact }) {
  return (
    <Panel title={at('escalate.impact.title')} icon={<Gauge size={18} aria-hidden="true" />}>
      <KeyValueList
        rows={[
          { id: 'original', label: at('escalate.impact.original'), value: impact.originalCompletion ? formatDate(impact.originalCompletion) : null },
          { id: 'projected', label: at('escalate.impact.projected'), value: impact.projectedCompletion ? formatDate(impact.projectedCompletion) : null },
          { id: 'delay', label: at('escalate.impact.delay'), value: delayText(impact) },
        ]}
      />
      <h3 className="escalation__heading">{at('escalate.risks.title')}</h3>
      {impact.risks.length === 0 ? (
        <p className="action-page__muted">{at('escalate.risks.none')}</p>
      ) : (
        <ul className="impact-checklist">
          {impact.risks.map((risk) => (
            <li key={risk.key} className="impact-checklist__item impact-checklist__item--warn">
              <AlertTriangle size={18} aria-hidden="true" />
              <span>{riskText(risk)}</span>
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}

type RecipientsCardProps = {
  recipient: EscalationParty
  cc: readonly EscalationParty[]
  dueAt: string
  overdue?: boolean
  /** Before submitting nobody has been told, so only the names show. */
  submitted: boolean
  /** The recipient's own buttons. */
  children?: ReactNode
}

/** Who has the escalation, who is copied in, and by when an answer is due. */
export function RecipientsCard({ recipient, cc, dueAt, overdue = false, submitted, children }: RecipientsCardProps) {
  const party = (heading: string, { label, people }: EscalationParty) => (
    <div key={`${heading}:${label}`} className="escalation__party">
      <h3 className="escalation__heading">
        {heading}: {label}
      </h3>
      {people.length === 0 ? (
        <p className="action-page__muted">{at('escalate.people.none')}</p>
      ) : (
        <ul className="escalation__people">
          {people.map((person, index) => {
            const state = submitted ? personState(person) : null
            return (
              // Two people can share a name.
              <li key={`${person.name}:${index}`}>
                <span className="escalation__person">{person.name}</span>
                {state ? <StatusBadge label={state.label} tone={state.tone} /> : null}
                {state?.time ? <span className="action-page__muted">{state.time}</span> : null}
              </li>
            )
          })}
        </ul>
      )}
    </div>
  )
  return (
    <Panel title={at('escalate.people.title')} icon={<BellRing size={18} aria-hidden="true" />}>
      <div className="escalation__due">
        <span>
          {at('escalate.people.due')} <strong>{formatMoment(dueAt)}</strong>
        </span>
        {overdue ? <StatusBadge label={at('approval.status.Overdue')} tone="danger" /> : null}
      </div>
      {party(at('escalate.people.primary'), recipient)}
      {cc.map((copy) => party(at('escalate.people.cc'), copy))}
      {children}
    </Panel>
  )
}

/** What happened, oldest first, with the notes and the resolution's summary. */
export function ActivityCard({ events }: { events: readonly EscalationEvent[] }) {
  return (
    <Panel title={at('escalate.activity.title')} icon={<MessageSquareText size={18} aria-hidden="true" />}>
      <ol className="escalation__events">
        {events.map((event, index) => (
          <li key={`${event.at}:${index}`}>
            <strong>{at(`escalate.activity.kinds.${event.kind}`, { level: event.level })}</strong>
            <span className="action-page__muted">{[event.byName, formatMoment(event.at)].filter(Boolean).join(' · ')}</span>
            {event.text ? <p>{event.text}</p> : null}
          </li>
        ))}
      </ol>
    </Panel>
  )
}
