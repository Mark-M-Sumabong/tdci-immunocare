import { Hourglass } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { CountdownCard } from '../../../../../../components/feedback/CountdownCard.tsx'
import { formatDateWithWeekday } from '../../../../create/format.ts'
import { formatDays, slaLabel, slaTone } from '../../../detailText.ts'
import { slaText } from '../slaText.ts'
import type { SlaCountdownData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/** SLA Countdown: the SLA's time left or overdue, the time it took once closed, or why there is none (S13). */
export function SlaCountdownSection({ data }: { data: SlaCountdownData | null }) {
  if (!data) {
    return (
      <Panel title={slaText('countdown.title')} icon={<Hourglass size={18} aria-hidden="true" />}>
        <SectionFailed />
      </Panel>
    )
  }
  const status = { label: slaLabel(data.status), tone: slaTone(data.status) }
  const due = data.dueDate ? formatDateWithWeekday(data.dueDate) : null
  const days = data.days !== null ? formatDays(data.days) : null
  switch (data.kind) {
    case 'running':
      return (
        <CountdownCard
          title={slaText('countdown.title')}
          value={days}
          unit={slaText('countdown.left')}
          caption={due ? slaText('countdown.due', { date: due }) : undefined}
          status={status}
        />
      )
    case 'overdue':
      return (
        <CountdownCard
          title={slaText('countdown.title')}
          value={days}
          unit={slaText('countdown.overdue')}
          caption={due ? slaText('countdown.wasDue', { date: due }) : undefined}
          status={status}
        />
      )
    case 'closed':
      return (
        <CountdownCard
          title={slaText('countdown.resultTitle')}
          value={days}
          unit={slaText('countdown.taken')}
          caption={due ? slaText('countdown.due', { date: due }) : undefined}
          status={status}
        />
      )
    case 'not-started':
      return <CountdownCard title={slaText('countdown.title')} value={null} caption={slaText('countdown.notStarted')} status={status} />
    default:
      return <CountdownCard title={slaText('countdown.title')} value={null} caption={slaText('countdown.notApplicable')} status={status} />
  }
}
