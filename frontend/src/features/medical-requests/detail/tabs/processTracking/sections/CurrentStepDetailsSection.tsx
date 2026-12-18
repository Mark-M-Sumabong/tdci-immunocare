import { ArrowRight, MapPin } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { InfoCallout } from '../../../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../../../components/feedback/StatusBadge.tsx'
import { KeyValueList, type KeyValueRow } from '../../../../../../components/layout/KeyValueCard.tsx'
import { formatDateWithWeekday, formatMoment, formatTime } from '../../../../create/format.ts'
import { ptText, remarkText, stepBadge } from '../processTrackingText.ts'
import type { CurrentStepDetailsData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/**
 * Current Step Details: the step in progress, its appointment and clinic when it has them, who is responsible, and
 * what comes next. A closed request says so instead: completed (with the outcome for viewers who may see it) or ended,
 * with why (D5: never a note or clinical detail).
 */
export function CurrentStepDetailsSection({ data }: { data: CurrentStepDetailsData | null }) {
  return (
    <Panel title={ptText('current.title')} icon={<MapPin size={18} aria-hidden="true" />}>
      {data ? <CurrentStepBody data={data} /> : <SectionFailed />}
    </Panel>
  )
}

function CurrentStepBody({ data }: { data: CurrentStepDetailsData }) {
  if (data.closed) {
    const completed = data.closed.kind === 'completed'
    const reason = remarkText(data.closed.reason)
    return (
      <InfoCallout tone={completed ? 'success' : 'danger'} title={ptText(completed ? 'current.completedTitle' : 'current.endedTitle')}>
        <p>{reason || ptText(completed ? 'current.completed' : 'current.ended')}</p>
        {data.closed.at ? (
          <p className="process-tracking__muted">{ptText(completed ? 'current.completedAt' : 'current.endedAt', { time: formatMoment(data.closed.at) })}</p>
        ) : null}
      </InfoCallout>
    )
  }

  const rows: KeyValueRow[] = []
  if (data.step) {
    const badge = stepBadge(data.step.status)
    rows.push(
      { id: 'step', label: ptText('current.step'), value: <StatusBadge label={data.step.name} tone="info" /> },
      { id: 'status', label: ptText('current.status'), value: <StatusBadge label={badge.label} tone={badge.tone} /> },
    )
  }
  if (data.scheduledDate) {
    const date = formatDateWithWeekday(data.scheduledDate.date)
    rows.push({
      id: 'scheduled',
      label: ptText('current.scheduledDate'),
      value: data.scheduledDate.time ? ptText('current.scheduledAt', { date, time: formatTime(data.scheduledDate.time) }) : date,
    })
  }
  if (data.clinic) {
    rows.push({ id: 'clinic', label: ptText('current.clinic'), value: data.clinic })
  }
  rows.push({ id: 'owner', label: ptText('current.owner'), value: data.owner })

  return (
    <div className="process-tracking__current">
      <KeyValueList rows={rows} />
      {data.next ? (
        <InfoCallout tone="info" title={ptText('current.next')} icon={<ArrowRight size={18} />}>
          <p className="process-tracking__next-name">{data.next.name}</p>
          {data.next.startsWhen ? <p className="process-tracking__muted">{ptText('current.startsWhen', { when: data.next.startsWhen })}</p> : null}
        </InfoCallout>
      ) : (
        <p className="process-tracking__muted">{ptText('current.lastStep')}</p>
      )}
    </div>
  )
}
