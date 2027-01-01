import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { formatDate, formatTime } from '../../../utils/format.ts'
import { codeText, counted } from '../clinicText.ts'
import type { ClinicImpact } from '../types.ts'

type ImpactNoticeProps = { impact: ClinicImpact; agreed: boolean; onAgree: (agreed: boolean) => void; disabled?: boolean }

/** What a change does to booked appointments, before it is saved (section 3.3). Nothing is moved by it. */
export function ImpactNotice({ impact: { affected, items, overbookedSlots }, agreed, onAgree, disabled }: ImpactNoticeProps) {
  const unlisted = affected - items.length
  return (
    <InfoCallout tone="warning" title={affected > 0 ? counted('impact.title', affected) : undefined}>
      {affected > 0 ? (
        <>
          <p>{counted('impact.text', affected)}</p>
          {items.length > 0 ? (
            <ul className="clinic-impact">
              {items.map((item) => (
                <li key={item.requestId}>
                  <span className="hub__strong">
                    {item.requestNumber} · {item.name}
                  </span>{' '}
                  {formatDate(item.date)}, {formatTime(item.startTime)}
                  {item.problem ? ` · ${codeText('problem', item.problem)}` : ''}
                </li>
              ))}
            </ul>
          ) : null}
          {unlisted > 0 ? <p>{counted(items.length > 0 ? 'impact.more' : 'impact.hidden', unlisted)}</p> : null}
        </>
      ) : null}
      {overbookedSlots > 0 ? <p>{counted('impact.overbooked', overbookedSlots)}</p> : null}
      {affected > 0 ? (
        <label className="clinic-check">
          <input type="checkbox" checked={agreed} disabled={disabled} onChange={(event) => onAgree(event.target.checked)} />
          {counted('impact.agree', affected)}
        </label>
      ) : null}
    </InfoCallout>
  )
}
