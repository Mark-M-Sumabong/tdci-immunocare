import { formatCount } from '../../../../utils/format.ts'
import { formatMoment } from '../../create/format.ts'
import { usePrintTime } from '../../detail/usePrintTime.ts'
import type { TrackingItem } from '../types.ts'
import { appointmentText, counted, ht, hubStatusLabel, issueLabel } from './hubText.ts'
import './PrintList.css'

export type PrintedList = {
  rows: readonly TrackingItem[]
  /** Every match, when more than the rows printed. */
  total: number
  /** What the list was narrowed by, one line each. */
  filters: readonly string[]
}

type PrintListProps = { tab: string; list: PrintedList }

/** The printed copy: only on paper, without photos, buttons or anything the table doesn't show. */
export function PrintList({ tab, list }: PrintListProps) {
  const printedAt = usePrintTime()
  const { rows, total, filters } = list
  const header = (id: string) => ht(`table.columns.${id}`)
  return (
    <div className="print-only print-list">
      <h1>{ht('print.title', { tab })}</h1>
      <p>{[...filters, counted('print.rows', rows.length), ht('print.printed', { time: formatMoment(printedAt) })].join(' · ')}</p>
      {total > rows.length ? <p>{ht('print.limited', { shown: formatCount(rows.length), total: formatCount(total) })}</p> : null}
      <table>
        <thead>
          <tr>
            {['request', 'crew', 'serviceType', 'clinic', 'appointment', 'status', 'progress'].map((id) => (
              <th key={id} scope="col">
                {header(id)}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((request) => (
            <tr key={request.id}>
              <th scope="row">{request.requestNumber}</th>
              <td>
                {request.crew.name}
                <br />
                {request.crew.code}
              </td>
              <td>{request.serviceType.name}</td>
              <td>{request.clinic?.name ?? '—'}</td>
              <td>{appointmentText(request.clinic) ?? '—'}</td>
              <td>{[hubStatusLabel(request.status), ...request.issues.map(issueLabel)].join(', ')}</td>
              <td>{request.progress.percent}%</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
