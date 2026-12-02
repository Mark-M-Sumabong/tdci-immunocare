import { ChevronRight, CircleAlert } from 'lucide-react'
import { Panel } from '../../components/Panel.tsx'
import { formatCount, formatDate } from '../../utils/format.ts'
import type { ActiveCase, CaseStatus } from './casesForAction.ts'
import './ActiveCases.css'

const statusLabel: Record<CaseStatus, string> = {
  'pending-results': 'Pending Results',
  'for-renewal': 'For Renewal',
  'in-process': 'In Process',
  'for-review': 'For Review',
}

type ActiveCasesProps = {
  cases: ActiveCase[]
  /** All cases needing action (the badge), which can be more than the rows shown. */
  totalCount: number
  className?: string
}

/** "Active Medical Cases (For Action)": the most urgent cases, with a badge for the full count. */
export function ActiveCases({ cases, totalCount, className }: ActiveCasesProps) {
  return (
    <Panel
      title="Active Medical Cases (For Action)"
      icon={<CircleAlert className="cases__title-icon" size={18} aria-hidden="true" />}
      className={className}
      action={
        <span className="cases__header-end">
          <span className="cases__badge" aria-label={`${formatCount(totalCount)} cases in total`}>
            {formatCount(totalCount)}
          </span>
          <button type="button" className="panel-link" title="Opens the case list once it is built">
            View All
            <ChevronRight size={14} aria-hidden="true" />
          </button>
        </span>
      }
    >
      {cases.length === 0 ? (
        <p className="cases__empty">No cases need action.</p>
      ) : (
        <div className="cases">
          <table className="cases__table">
            <thead>
              <tr>
                <th scope="col">Crew Name</th>
                <th scope="col">Case / Requirement</th>
                <th scope="col">Status</th>
                <th scope="col">Due Date</th>
              </tr>
            </thead>
            <tbody>
              {cases.map((item) => {
                const { familyName, givenName } = item.crew
                const initials = `${givenName.charAt(0)}${familyName.charAt(0)}`.toUpperCase()
                return (
                  <tr key={item.id}>
                    <td className="cases__crew">
                      <span className="cases__avatar" aria-hidden="true">
                        {initials}
                      </span>
                      <span className="cases__name">
                        {familyName}, {givenName}
                      </span>
                    </td>
                    <td className="cases__requirement">{item.requirement}</td>
                    <td className="cases__status">
                      <span className={`status-pill status-pill--${item.status}`}>{statusLabel[item.status]}</span>
                    </td>
                    <td className="cases__due">
                      <time dateTime={item.dueDate}>{formatDate(item.dueDate)}</time>
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </Panel>
  )
}
