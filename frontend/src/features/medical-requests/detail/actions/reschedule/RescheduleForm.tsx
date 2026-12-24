import { useState } from 'react'
import { CalendarCheck, CalendarClock, CalendarSearch, RefreshCw, TriangleAlert, Wallet } from 'lucide-react'
import { Panel } from '../../../../../components/Panel.tsx'
import { addMonths, monthOf } from '../../../../../components/calendar/calendarDates.ts'
import { SlotPicker } from '../../../../../components/calendar/SlotPicker.tsx'
import { MoneyText } from '../../../../../components/data/MoneyText.tsx'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../../components/feedback/StatusBadge.tsx'
import { SelectField } from '../../../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../../../components/form/TextareaWithCounter.tsx'
import { KeyValueList } from '../../../../../components/layout/KeyValueCard.tsx'
import { formatDate, formatTime } from '../../../create/format.ts'
import type { RequestDetail } from '../../../types/requestDetail.ts'
import { st } from '../../scheduleDialogShared.ts'
import { DraftCallout } from '../DraftCallout.tsx'
import { ImpactChecklist } from '../ImpactChecklist.tsx'
import { at } from '../actionText.ts'
import type { ReschedulePreview } from '../types.ts'
import { OTHER_REASON, REASON_TEXT_MAX, rescheduleDays, slotText } from './rescheduleForm.ts'
import type { RescheduleState } from './useReschedule.ts'

const MONTHS_AHEAD = 12

type RescheduleFormProps = {
  detail: RequestDetail
  reschedule: RescheduleState
  /** Opens the Escalate page, which the check of repeated reschedules suggests; left out where it isn't offered. */
  onEscalate?: () => void
}

/** The appointment held now, the clinic's live calendar, the new slot with its reason, and what the move would affect. */
export function RescheduleForm({ detail, reschedule, onEscalate }: RescheduleFormProps) {
  const [choosingClinic, setChoosingClinic] = useState(false)
  const { source, form, held, calendar, errors, impact } = reschedule
  if (!source || !form) {
    return null
  }
  const { schedule } = source.options
  const busy = reschedule.busy !== null
  const clinics = schedule.clinics.map((clinic) => ({ value: String(clinic.id), label: `${clinic.name}, ${clinic.city}` }))
  const anotherClinic = form.clinicId !== null
  const clinicName = calendar?.schedule.clinic.name ?? schedule.clinics.find((clinic) => clinic.id === form.clinicId)?.name ?? schedule.clinic.name
  const thisMonth = monthOf(new Date().toISOString().slice(0, 10))

  return (
    <>
      {source.draft ? <DraftCallout createdAt={source.draft.createdAt} busy={busy} onDiscard={reschedule.discardDraft} /> : null}

      <Panel
        title={at('reschedule.current.title')}
        icon={<CalendarCheck size={18} aria-hidden="true" />}
        action={
          <StatusBadge
            label={at(detail.status === 'Scheduled' ? 'reschedule.current.confirmed' : 'reschedule.current.unconfirmed')}
            tone={detail.status === 'Scheduled' ? 'success' : 'warning'}
          />
        }
      >
        <KeyValueList
          rows={[
            { id: 'clinic', label: at('edit.fields.clinicId'), value: `${schedule.clinic.name}, ${schedule.clinic.city}` },
            { id: 'date', label: at('edit.fields.appointmentDate'), value: held ? formatDate(held.appointmentDate) : null },
            { id: 'time', label: at('edit.fields.appointmentStartTime'), value: held ? formatTime(held.appointmentStartTime) : null },
            { id: 'count', label: at('reschedule.current.count'), value: at('reschedule.current.countValue', { done: schedule.rescheduleCount, max: schedule.maxReschedules }) },
          ]}
        />
      </Panel>

      <Panel
        title={at('reschedule.availability.title')}
        icon={<CalendarSearch size={18} aria-hidden="true" />}
        action={
          <button type="button" className="button button--small" onClick={reschedule.checkAvailability} disabled={busy}>
            <RefreshCw size={14} aria-hidden="true" />
            {at('reschedule.availability.check')}
          </button>
        }
      >
        <div className="edit-form">
          <p className="action-page__muted">{at('reschedule.availability.intro', { clinic: clinicName, earliest: formatDate(source.options.earliestDate) })}</p>
          {choosingClinic || anotherClinic ? (
            <div className="reschedule-form__clinic">
              <SelectField
                id="reschedule-clinicId"
                label={at('edit.fields.clinicId')}
                options={clinics}
                value={String(form.clinicId ?? held?.clinicId ?? '')}
                onChange={(value) => reschedule.setClinic(Number(value))}
                hint={at('reschedule.availability.clinicHint')}
                error={errors.clinicId}
                disabled={busy}
              />
              <button
                type="button"
                className="button button--small"
                disabled={busy}
                onClick={() => {
                  setChoosingClinic(false)
                  if (anotherClinic) {
                    reschedule.setClinic(null)
                  }
                }}
              >
                {at('reschedule.availability.keepClinic')}
              </button>
            </div>
          ) : (
            <div>
              <button type="button" className="button button--small" onClick={() => setChoosingClinic(true)} disabled={busy}>
                {at('reschedule.availability.changeClinic')}
              </button>
            </div>
          )}
          <SlotPicker
            name="reschedule-time"
            month={reschedule.month}
            onMonthChange={reschedule.setMonth}
            days={calendar ? rescheduleDays(calendar) : []}
            value={{ date: form.date, time: form.time }}
            onChange={(choice) => reschedule.setSlot(choice.date, choice.time)}
            minMonth={thisMonth}
            maxMonth={addMonths(thisMonth, MONTHS_AHEAD)}
            loading={reschedule.calendarLoading}
            problem={reschedule.calendarError ? st('calendar.failed', { message: reschedule.calendarError }) : undefined}
            dateError={errors.appointmentDate}
            timeError={errors.appointmentStartTime}
            required
            locale="en"
            texts={{
              calendarLabel: at('reschedule.availability.calendar'),
              slotsLabel: st('calendar.slots'),
              previousMonth: st('calendar.previousMonth'),
              nextMonth: st('calendar.nextMonth'),
              loading: st('calendar.loading'),
              chooseDateFirst: st('calendar.chooseDateFirst'),
              noSlots: st('calendar.noSlots'),
              required: st('required'),
            }}
          />
          {reschedule.lost ? (
            <p className="field__error" role="alert">
              {at('reschedule.availability.lost')}
            </p>
          ) : null}
        </div>
      </Panel>

      <Panel title={at('reschedule.details.title')} icon={<CalendarClock size={18} aria-hidden="true" />}>
        <div className="edit-form">
          <KeyValueList
            rows={[
              { id: 'slot', label: at('reschedule.details.slot'), value: form.date && form.time ? slotText(form.date, form.time) : at('reschedule.details.none') },
              { id: 'clinic', label: at('edit.fields.clinicId'), value: clinicName },
            ]}
          />
          <SelectField
            id="reschedule-reasonCode"
            label={at('reschedule.details.reason')}
            placeholder={at('reschedule.details.reasonPlaceholder')}
            options={schedule.reasons.map((reason) => ({ value: reason.code, label: reason.name }))}
            value={form.reasonCode}
            onChange={(code) => reschedule.setReason('reasonCode', code)}
            required
            requiredText={st('required')}
            error={errors.reasonCode}
            disabled={busy}
          />
          <TextareaWithCounter
            id="reschedule-reasonText"
            label={at('reschedule.details.remarks')}
            value={form.reasonText}
            onChange={(text) => reschedule.setReason('reasonText', text)}
            maxLength={REASON_TEXT_MAX}
            required={form.reasonCode === OTHER_REASON}
            requiredText={st('required')}
            hint={at('edit.remarksHint')}
            error={errors.reasonText}
            disabled={busy}
            formatCount={(used, max) => st('count', { used, max })}
            formatRemaining={(count) => st('remaining', { count })}
          />
        </div>
      </Panel>

      <ImpactChecklist title={at('reschedule.impactTitle')} checks={impact.preview?.checks ?? null} checking={impact.checking} error={impact.error} />
      {onEscalate && impact.preview?.checks.some((check) => check.key === 'reschedule-count' && check.status !== 'pass') ? (
        <div>
          <button type="button" className="button button--small" onClick={onEscalate}>
            <TriangleAlert size={14} aria-hidden="true" />
            {at('reschedule.escalate')}
          </button>
        </div>
      ) : null}
      {impact.preview?.needsReconfirmation ? (
        <InfoCallout tone="warning" title={at('reschedule.reconfirm.title')}>
          <p>{at('reschedule.reconfirm.text')}</p>
        </InfoCallout>
      ) : null}
      {impact.preview?.estimate ? <EstimatePanel estimate={impact.preview.estimate} /> : null}
    </>
  )
}

/** Another clinic has its own prices: only for whoever may see costs (the server leaves it out otherwise). */
function EstimatePanel({ estimate }: { estimate: NonNullable<ReschedulePreview['estimate']> }) {
  const { before, after } = estimate
  const split = (side: typeof after) => (
    <>
      <MoneyText money={side.total} /> ({at('edit.effect.company')} <MoneyText money={side.company} /> · {at('edit.effect.crew')} <MoneyText money={side.crew} />)
    </>
  )
  return (
    <Panel title={at('reschedule.estimate.title')} icon={<Wallet size={18} aria-hidden="true" />}>
      <KeyValueList
        rows={[
          { id: 'before', label: at('reschedule.estimate.before'), value: split(before) },
          { id: 'after', label: at('reschedule.estimate.after'), value: split(after) },
        ]}
      />
      {after.incomplete ? <p className="action-page__muted">{at('edit.effect.incomplete')}</p> : null}
    </Panel>
  )
}
