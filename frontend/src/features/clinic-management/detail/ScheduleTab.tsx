import { useState } from 'react'
import { addMonths, monthOf } from '../../../components/calendar/calendarDates.ts'
import { MonthCalendar } from '../../../components/calendar/MonthCalendar.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { KeyValueList } from '../../../components/layout/KeyValueCard.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { appPaths } from '../../../routes/appRoute.ts'
import { formatDate } from '../../../utils/format.ts'
import { followLink } from '../../medical-requests/list/followLink.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import { codeText, counted, ct, hoursText } from '../clinicText.ts'
import { WEEKDAYS, type ClinicDay } from '../types.ts'
import { CardAction, type ClinicTabProps } from './clinicTab.tsx'
import { DayDetails } from './DayDetails.tsx'
import { dayState } from './dayText.ts'
import { ClosureDialog, ReopenDialog, WeekDialog } from './ScheduleDialogs.tsx'

/** How far the calendar goes. A closure reaches at most two years ahead. */
const MONTHS_BACK = 12
const MONTHS_AHEAD = 24

type Editing = 'week' | { close: string } | { reopen: { id: number; date: string } }

/** The week, a month with how full each day is, and the closures to come. */
export function ScheduleTab({ detail, canManage, busy, service, onSaved, onOutdated }: ClinicTabProps) {
  const { clinic, today, closures, version } = detail
  const thisMonth = monthOf(today)
  const [month, setMonth] = useState(thisMonth)
  const [day, setDay] = useState(today)
  const [editing, setEditing] = useState<Editing | null>(null)
  const calendar = useKept(`${month} ${version}`, (signal) => service.calendar(clinic.id, month, signal))
  // The last month stays until the next one arrives; its days must not stand under another month's name.
  const shown = calendar.value?.month === month ? calendar.value : null
  const days = new Map<string, ClinicDay>((shown?.days ?? []).map((one) => [one.date, one]))
  const chosen = days.get(day) ?? null
  const closure = closures.find((one) => one.date === day) ?? null
  const close = () => setEditing(null)
  const dialog = {
    detail,
    service,
    onOutdated,
    onClose: close,
    onSaved: (message: string) => {
      close()
      onSaved(message)
    },
  }
  const affected = appPaths.clinic(clinic.id, 'appointments', true)
  return (
    <div className="clinic__schedule">
      <Panel title={ct('week.title')} action={canManage ? <CardAction label={ct('week.edit')} disabled={busy} onClick={() => setEditing('week')} /> : undefined}>
        <KeyValueList
          rows={[
            ...WEEKDAYS.map((weekday) => ({ id: weekday, label: codeText('day', weekday), value: hoursText(detail.hours, weekday) })),
            { id: 'slot', label: ct('week.slotLengthShort'), value: counted('week.minutes', detail.slotLengthMinutes) },
            { id: 'capacity', label: ct('week.capacity'), value: detail.capacityPerSlot },
          ]}
        />
        <p className="hub__muted clinic__clock">{ct('week.clock', { zone: detail.timeZoneId })}</p>
      </Panel>
      <Panel
        title={ct('calendar.title')}
        action={canManage ? <CardAction label={ct('closures.add')} text={ct('closures.addShort')} disabled={busy} onClick={() => setEditing({ close: day < today ? today : day })} /> : undefined}
      >
        {shown && !shown.offered ? (
          <InfoCallout>
            <p>{ct('calendar.notOffered')}</p>
          </InfoCallout>
        ) : null}
        {calendar.error ? (
          <InfoCallout tone="danger" title={ct('calendar.loadFailed')}>
            <p>{calendar.error}</p>
            <button type="button" className="button button--small" onClick={calendar.retry}>
              {ct('retry')}
            </button>
          </InfoCallout>
        ) : null}
        <div className="clinic__calendar">
          <div>
            <MonthCalendar
              label={ct('calendar.title')}
              month={month}
              onMonthChange={setMonth}
              value={day}
              onChange={setDay}
              getDayState={(date) => dayState(days.get(date))}
              minMonth={addMonths(thisMonth, -MONTHS_BACK)}
              maxMonth={addMonths(thisMonth, MONTHS_AHEAD)}
              today={today}
              previousMonthLabel={ct('calendar.previous')}
              nextMonthLabel={ct('calendar.next')}
              loading={!shown && calendar.busy}
              loadingText={ct('calendar.loading')}
              locale="en"
            />
            <ul className="clinic__legend" aria-label={ct('calendar.legend')}>
              {(['available', 'limited', 'closed'] as const).map((tone) => (
                <li key={tone} className={`clinic__legend-item--${tone}`}>
                  {ct(`calendar.tone.${tone}`)}
                </li>
              ))}
            </ul>
          </div>
          <div aria-live="polite">
            {chosen ? (
              <DayDetails day={chosen} capacityPerSlot={detail.capacityPerSlot}>
                {chosen.affected > 0 ? (
                  <a className="panel-link" href={affected} onClick={(event) => followLink(event, affected)}>
                    {counted('appointments.showAffected', detail.affectedAppointments)}
                  </a>
                ) : null}
                {canManage && day >= today ? (
                  <button type="button" className="button button--small" disabled={busy} onClick={() => setEditing(closure ? { reopen: closure } : { close: day })}>
                    {ct(closure ? 'closures.reopen' : 'closures.closeDay')}
                  </button>
                ) : null}
              </DayDetails>
            ) : (
              <p className="hub__note">{ct('calendar.choose')}</p>
            )}
          </div>
        </div>
      </Panel>
      <Panel title={ct('closures.title')} className="clinic__closures">
        {closures.length === 0 ? (
          <p className="hub__note">{ct('panel.noClosures')}</p>
        ) : (
          <ul className="hub__preview-list">
            {closures.map((one) => (
              <li key={one.id}>
                <span className="hub__stack">
                  <span className="hub__strong">{formatDate(one.date)}</span>
                  {one.reason ? <span className="hub__muted">{one.reason}</span> : null}
                </span>
                {canManage ? (
                  <CardAction text={ct('closures.reopen')} label={ct('closures.reopenOne', { date: formatDate(one.date) })} disabled={busy} onClick={() => setEditing({ reopen: one })} />
                ) : null}
              </li>
            ))}
          </ul>
        )}
      </Panel>
      {editing === 'week' ? (
        <WeekDialog {...dialog} />
      ) : editing && 'close' in editing ? (
        <ClosureDialog {...dialog} day={editing.close} />
      ) : editing ? (
        <ReopenDialog {...dialog} closure={editing.reopen} />
      ) : null}
    </div>
  )
}
