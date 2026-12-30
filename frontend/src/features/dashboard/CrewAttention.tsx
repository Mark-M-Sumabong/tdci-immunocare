import { ChevronRight, CircleAlert } from 'lucide-react'
import { Panel } from '../../components/Panel.tsx'
import { formatCount, formatDate } from '../../utils/format.ts'
import { blockerText, codeText, daysText } from '../workforce-readiness/workforceText.ts'
import type { CrewForAttention } from './crewAttention.types.ts'
import './CrewAttention.css'

type CrewAttentionProps = {
  attention: CrewForAttention
  /** Opens the full list; without it (no access to that page) there is no View All. */
  onViewAll?: () => void
  className?: string
}

/** "Crew Needing Attention": the soonest to join of those who won't be ready, with a badge for the full count. */
export function CrewAttention({ attention, onViewAll, className }: CrewAttentionProps) {
  const { totalCount, items } = attention
  return (
    <Panel
      title="Crew Needing Attention"
      icon={<CircleAlert className="attention__title-icon" size={18} aria-hidden="true" />}
      className={className}
      action={
        <span className="attention__header-end">
          <span className="attention__badge">
            {formatCount(totalCount)}
            <span className="visually-hidden"> crew in total</span>
          </span>
          {onViewAll && (
            <button type="button" className="panel-link" onClick={onViewAll}>
              View All
              <ChevronRight size={14} aria-hidden="true" />
            </button>
          )}
        </span>
      }
    >
      <p className="attention__note">Joining within 30 days, not ready, and nothing will finish in time.</p>
      {items === null ? (
        <p className="attention__empty">Names are shown to users with access to Workforce Readiness.</p>
      ) : items.length === 0 ? (
        <p className="attention__empty">No one needs attention.</p>
      ) : (
        <div className="attention">
          <table className="attention__table">
            <thead>
              <tr>
                <th scope="col">Crew Name</th>
                <th scope="col">What’s in the Way</th>
                <th scope="col">Progress</th>
                <th scope="col">Joining</th>
              </tr>
            </thead>
            <tbody>
              {items.map((crew) => (
                <tr key={crew.employeeNumber}>
                  <td className="attention__crew">
                    <span className="attention__avatar" aria-hidden="true">
                      {initialsOf(crew.name)}
                    </span>
                    <span className="attention__name">
                      {crew.name}
                      <span className="attention__small">{crew.vessel}</span>
                    </span>
                  </td>
                  <td className="attention__blocker">{crew.blocker ? blockerText(crew.blocker) : '—'}</td>
                  <td className="attention__progress">
                    <span className={`status-pill status-pill--${crew.progress}`}>{codeText('progress', crew.progress)}</span>
                  </td>
                  <td className="attention__joining">
                    <time dateTime={crew.joiningDate}>{formatDate(crew.joiningDate)}</time>
                    <span className="attention__small">{daysText(crew.daysToJoining)}</span>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Panel>
  )
}

/** "Dela Cruz, Mark" → "MD", as before. */
function initialsOf(name: string): string {
  const [family = '', given = ''] = name.split(',').map((part) => part.trim())
  return `${given.charAt(0)}${family.charAt(0)}`.toUpperCase()
}
