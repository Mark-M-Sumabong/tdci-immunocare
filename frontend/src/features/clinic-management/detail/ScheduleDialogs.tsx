import { useState } from 'react'
import { TextField } from '../../../components/form/TextField.tsx'
import { formatDate } from '../../../utils/format.ts'
import { ct } from '../clinicText.ts'
import { weekOf } from '../weekForm.ts'
import { WeekHoursField } from '../WeekHoursField.tsx'
import { ChangeDialog, type ChangeDialogProps } from './ChangeDialog.tsx'
import { missingWeek, weekInput, type WeekForm } from './changeForms.ts'
import { useClinicChange } from './useClinicChange.ts'

/** The week's hours, the length of a slot and how many it takes. */
export function WeekDialog({ detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps) {
  const [form, setForm] = useState<WeekForm>(() => ({
    week: weekOf(detail.hours),
    slotLength: String(detail.slotLengthMinutes),
    capacity: String(detail.capacityPerSlot),
  }))
  const change = useClinicChange({
    version: detail.version,
    fields: ['hours', 'slotLengthMinutes', 'capacityPerSlot'],
    onSaved: () => onSaved(ct('week.saved')),
    onOutdated,
  })
  const { busy, fields } = change
  const set = (patch: Partial<WeekForm>) => {
    setForm((current) => ({ ...current, ...patch }))
    change.edited()
  }
  const { id } = detail.clinic
  return (
    <ChangeDialog
      title={ct('week.edit')}
      description={ct('week.text')}
      size="wide"
      change={change}
      onClose={onClose}
      onSubmit={() =>
        void change.submit({
          missing: missingWeek(form),
          look: () => service.impact(id, { schedule: weekInput(form) }),
          send: ({ version, agreed }) => service.setSchedule(id, { ...weekInput(form), affectedAppointments: agreed, version }),
        })
      }
    >
      <WeekHoursField week={form.week} disabled={busy} error={fields.hours} onChange={(week) => set({ week })} />
      <div className="clinics__form-row clinic-form-row--two">
        <TextField
          label={ct('week.slotLength')}
          value={form.slotLength}
          maxLength={4}
          required
          disabled={busy}
          hint={ct('week.slotLengthHint')}
          error={fields.slotLengthMinutes}
          onChange={(slotLength) => set({ slotLength })}
        />
        <TextField
          label={ct('week.capacity')}
          value={form.capacity}
          maxLength={4}
          required
          disabled={busy}
          hint={ct('week.capacityHint')}
          error={fields.capacityPerSlot}
          onChange={(capacity) => set({ capacity })}
        />
      </div>
    </ChangeDialog>
  )
}

/** Closes a day, or several. */
export function ClosureDialog({ day, detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps & { /** The one chosen in the calendar. */ day: string }) {
  const [form, setForm] = useState({ from: day, to: '', reason: '' })
  const change = useClinicChange({ version: detail.version, fields: ['from', 'to', 'reason'], onSaved: () => onSaved(ct('closures.saved')), onOutdated })
  const { busy, fields } = change
  const set = (patch: Partial<typeof form>) => {
    setForm((current) => ({ ...current, ...patch }))
    change.edited()
  }
  const { id } = detail.clinic
  const closure = { from: form.from || null, to: form.to || null, reason: form.reason.trim() || null }
  return (
    <ChangeDialog
      title={ct('closures.add')}
      description={ct('closures.text')}
      submitLabel={ct('closures.add')}
      change={change}
      onClose={onClose}
      onSubmit={() =>
        void change.submit({
          missing: form.from ? {} : { from: ct('closures.chooseDay') },
          look: () => service.impact(id, { closure }),
          send: ({ version, key, agreed }) => service.addClosure(id, { ...closure, affectedAppointments: agreed, version }, key),
        })
      }
    >
      <div className="clinics__form-row clinic-form-row--two">
        <TextField label={ct('closures.from')} type="date" value={form.from} min={detail.today} required disabled={busy} error={fields.from} onChange={(from) => set({ from })} />
        <TextField
          label={ct('closures.to')}
          type="date"
          value={form.to}
          min={form.from || detail.today}
          disabled={busy}
          hint={ct('closures.toHint')}
          error={fields.to}
          onChange={(to) => set({ to })}
        />
      </div>
      <TextField
        label={ct('closures.reason')}
        value={form.reason}
        maxLength={100}
        disabled={busy}
        hint={ct('closures.reasonHint')}
        error={fields.reason}
        onChange={(reason) => set({ reason })}
      />
    </ChangeDialog>
  )
}

/** Opens a closed day again. That takes no appointment its place. */
export function ReopenDialog({ closure, detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps & { closure: { id: number; date: string } }) {
  const date = formatDate(closure.date)
  const change = useClinicChange({ version: detail.version, fields: [], onSaved: () => onSaved(ct('closures.reopened', { date })), onOutdated })
  return (
    <ChangeDialog
      title={ct('closures.reopen')}
      description={ct('closures.reopenText', { date })}
      submitLabel={ct('closures.reopen')}
      change={change}
      onClose={onClose}
      onSubmit={() => void change.submit({ send: ({ version }) => service.removeClosure(detail.clinic.id, closure.id, version) })}
    />
  )
}
