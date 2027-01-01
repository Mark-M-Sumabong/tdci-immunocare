import { Plus, X } from 'lucide-react'
import { useState } from 'react'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { SelectableCardGroup } from '../../../components/form/SelectableCardGroup.tsx'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../components/form/TextareaWithCounter.tsx'
import { TextField } from '../../../components/form/TextField.tsx'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import { ZONES } from '../addClinic.ts'
import { codeText, counted, ct } from '../clinicText.ts'
import { ServicesField } from '../ServicesField.tsx'
import { CLINIC_STATUSES, type ClinicPerson, type ClinicStatus } from '../types.ts'
import { ChangeDialog, type ChangeDialogProps } from './ChangeDialog.tsx'
import {
  accreditationForms,
  accreditationsInput,
  CONTACT_FIELDS,
  contactForm,
  contactInput,
  DETAIL_FIELDS,
  detailsForm,
  detailsInput,
  missingAccreditations,
  missingDetails,
  newAccreditation,
  switchesFor,
  type AccreditationForm,
  type ContactForm,
  type DetailsForm,
} from './changeForms.ts'
import { useClinicChange } from './useClinicChange.ts'

/** Name, city, address, phone, email and time zone. */
export function DetailsDialog({ detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps) {
  const [form, setForm] = useState(() => detailsForm(detail))
  const change = useClinicChange({ version: detail.version, fields: DETAIL_FIELDS, onSaved: () => onSaved(ct('details.saved')), onOutdated })
  const { busy, fields } = change
  const set = (patch: Partial<DetailsForm>) => setForm((current) => ({ ...current, ...patch }))
  // The zone it has may be one this browser doesn't list.
  const zones = ZONES.some(({ value }) => value === detail.timeZoneId) ? ZONES : [{ value: detail.timeZoneId, label: detail.timeZoneId }, ...ZONES]
  return (
    <ChangeDialog
      title={ct('details.edit')}
      description={ct('details.text')}
      size="wide"
      change={change}
      onClose={onClose}
      onSubmit={() =>
        void change.submit({
          missing: missingDetails(form),
          send: ({ version }) => service.setDetails(detail.clinic.id, { ...detailsInput(form), version }),
        })
      }
    >
      <div className="clinics__form-row clinic-form-row--two">
        <TextField label={ct('add.name')} value={form.name} maxLength={150} required disabled={busy} error={fields.name} onChange={(name) => set({ name })} />
        <TextField label={ct('add.city')} value={form.city} maxLength={100} required disabled={busy} error={fields.city} onChange={(city) => set({ city })} />
        <TextField label={ct('details.phone')} type="tel" value={form.phone} maxLength={50} disabled={busy} error={fields.phone} onChange={(phone) => set({ phone })} />
        <TextField label={ct('details.email')} type="email" value={form.email} maxLength={254} disabled={busy} error={fields.email} onChange={(email) => set({ email })} />
      </div>
      <TextField label={ct('details.address')} value={form.address} maxLength={300} disabled={busy} error={fields.address} onChange={(address) => set({ address })} />
      <SelectField
        label={ct('add.timeZone')}
        options={zones}
        value={form.timeZoneId}
        required
        disabled={busy}
        hint={ct('details.timeZoneHint')}
        error={fields.timeZoneId}
        onChange={(timeZoneId) => set({ timeZoneId })}
      />
    </ChangeDialog>
  )
}

/** Active, not accredited or inactive, always with a reason. */
export function StatusDialog({ detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps) {
  const { id, status: current } = detail.clinic
  const [target, setTarget] = useState<ClinicStatus | null>(null)
  const [reason, setReason] = useState('')
  const change = useClinicChange({ version: detail.version, fields: ['active', 'reason'], onSaved: () => onSaved(ct('statusChange.saved')), onOutdated })
  const { busy, fields } = change
  // How many requests keep the clinic doesn't depend on the status chosen.
  const { value: open } = useKept('open requests', (signal) => service.impact(id, { status: { active: false, accredited: false } }, signal))
  return (
    <ChangeDialog
      title={ct('statusChange.change')}
      description={ct('statusChange.text', { status: codeText('status', current) })}
      change={change}
      onClose={onClose}
      onSubmit={() =>
        void change.submit({
          missing: { ...(target ? {} : { active: ct('statusChange.choose') }), ...(reason.trim() ? {} : { reason: ct('statusChange.enterReason') }) },
          send: ({ version }) => service.setStatus(id, { ...switchesFor(target ?? current, current), reason: reason.trim(), version }),
        })
      }
    >
      <SelectableCardGroup
        name="clinic-status"
        label={ct('statusChange.new')}
        options={CLINIC_STATUSES.filter((status) => status !== current).map((status) => ({
          value: status,
          label: codeText('status', status),
          description: ct(`statusChange.means.${status}`),
        }))}
        value={target}
        required
        disabled={busy}
        error={fields.active}
        onChange={setTarget}
      />
      <TextareaWithCounter label={ct('statusChange.reason')} value={reason} maxLength={300} rows={3} required disabled={busy} error={fields.reason} onChange={setReason} />
      <div role="status">
        {target && target !== 'active' && open?.openRequests ? (
          <InfoCallout>
            <p>{counted('statusChange.openRequests', open.openRequests)}</p>
          </InfoCallout>
        ) : null}
      </div>
    </ChangeDialog>
  )
}

/** The whole list, saved together. */
export function AccreditationsDialog({ detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps) {
  const [rows, setRows] = useState(() => accreditationForms(detail.clinic.accreditations))
  const change = useClinicChange({ version: detail.version, fields: ['accreditations'], onSaved: () => onSaved(ct('accreditations.saved')), onOutdated })
  const { busy, fields } = change
  const set = (row: number, patch: Partial<AccreditationForm>) => setRows((current) => current.map((one) => (one.row === row ? { ...one, ...patch } : one)))
  return (
    <ChangeDialog
      title={ct('accreditations.edit')}
      description={ct('accreditations.text')}
      size="wide"
      change={change}
      onClose={onClose}
      onSubmit={() =>
        void change.submit({
          missing: missingAccreditations(rows),
          send: ({ version }) => service.setAccreditations(detail.clinic.id, { accreditations: accreditationsInput(rows), version }),
        })
      }
    >
      {fields.accreditations ? (
        <p className="field__error" role="alert">
          {fields.accreditations}
        </p>
      ) : null}
      {rows.length === 0 ? <p className="hub__note">{ct('accreditations.none')}</p> : null}
      {rows.map((one, index) => (
        <div key={one.row} role="group" aria-label={ct('accreditations.row', { number: index + 1 })} className="clinic-accreditation">
          <TextField label={ct('accreditations.code')} value={one.code} maxLength={40} required disabled={busy} onChange={(code) => set(one.row, { code: code.toUpperCase() })} />
          <TextField label={ct('accreditations.name')} value={one.name} maxLength={100} required disabled={busy} onChange={(name) => set(one.row, { name })} />
          <TextField label={ct('accreditations.number')} value={one.number} maxLength={60} disabled={busy} onChange={(number) => set(one.row, { number })} />
          <TextField label={ct('accreditations.expiresOn')} type="date" value={one.expiresOn} disabled={busy} onChange={(expiresOn) => set(one.row, { expiresOn })} />
          <button
            type="button"
            className="week-hours__button"
            aria-label={ct('accreditations.remove', { number: index + 1 })}
            title={ct('accreditations.removeShort')}
            disabled={busy}
            onClick={() => setRows(rows.filter(({ row }) => row !== one.row))}
          >
            <X size={16} aria-hidden="true" />
          </button>
        </div>
      ))}
      <div>
        <button type="button" className="button button--small" disabled={busy} onClick={() => setRows([...rows, newAccreditation(rows)])}>
          <Plus size={16} aria-hidden="true" />
          {ct('accreditations.add')}
        </button>
      </div>
    </ChangeDialog>
  )
}

/** What the clinic offers. Taking a service away can affect appointments. */
export function ServicesDialog({ detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps) {
  const { id, services } = detail.clinic
  const [chosen, setChosen] = useState(() => services.map((one) => one.id))
  const change = useClinicChange({ version: detail.version, fields: ['serviceTypeIds'], onSaved: () => onSaved(ct('services.saved')), onOutdated })
  const options = useKept('services', (signal) => service.filterOptions(signal))
  // A service that is no longer active can stay, but not be added again.
  const addable = options.value?.addableServices ?? []
  const types = [...addable, ...services.filter((one) => !addable.some((other) => other.id === one.id))]
  return (
    <ChangeDialog
      title={ct('services.edit')}
      description={ct('services.text')}
      change={change}
      onClose={onClose}
      onSubmit={() =>
        void change.submit({
          look: () => service.impact(id, { serviceTypeIds: chosen }),
          send: ({ version, agreed }) => service.setServices(id, { serviceTypeIds: chosen, affectedAppointments: agreed, version }),
        })
      }
    >
      {options.error ? (
        <InfoCallout tone="danger">
          <p>{options.error}</p>
          <button type="button" className="button button--small" onClick={options.retry}>
            {ct('retry')}
          </button>
        </InfoCallout>
      ) : options.value ? (
        <ServicesField
          serviceTypes={types}
          chosen={chosen}
          disabled={change.busy}
          error={change.fields.serviceTypeIds}
          onChange={(ids) => {
            setChosen(ids)
            change.edited()
          }}
        />
      ) : (
        <p role="status">{ct('panel.loading')}</p>
      )}
    </ChangeDialog>
  )
}

/** A new contact, or one of the clinic's. Somebody who left is made inactive, never deleted. */
export function ContactDialog({ contact, detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps & { contact: ClinicPerson | null }) {
  const [form, setForm] = useState(() => contactForm(contact))
  const change = useClinicChange({ version: detail.version, fields: CONTACT_FIELDS, onSaved: () => onSaved(ct('contacts.saved', { name: form.name.trim() })), onOutdated })
  const { busy, fields } = change
  const set = (patch: Partial<ContactForm>) => setForm((current) => ({ ...current, ...patch }))
  const { id } = detail.clinic
  return (
    <ChangeDialog
      title={ct(contact ? 'contacts.edit' : 'contacts.add')}
      description={ct('contacts.text')}
      change={change}
      onClose={onClose}
      onSubmit={() =>
        void change.submit({
          missing: form.name.trim() ? {} : { name: ct('contacts.enterName') },
          send: ({ version, key }) => {
            const input = { ...contactInput(form), version }
            return contact ? service.setContact(id, contact.id, input) : service.addContact(id, input, key)
          },
        })
      }
    >
      <TextField label={ct('contacts.name')} value={form.name} maxLength={150} required disabled={busy} error={fields.name} onChange={(name) => set({ name })} />
      <TextField label={ct('contacts.title')} value={form.title} maxLength={100} disabled={busy} error={fields.title} onChange={(title) => set({ title })} />
      <TextField label={ct('details.email')} type="email" value={form.email} maxLength={254} disabled={busy} error={fields.email} onChange={(email) => set({ email })} />
      <TextField label={ct('details.phone')} type="tel" value={form.phone} maxLength={50} disabled={busy} error={fields.phone} onChange={(phone) => set({ phone })} />
      {contact ? (
        <label className="clinic-check">
          <input type="checkbox" checked={form.isActive} disabled={busy} onChange={(event) => set({ isActive: event.target.checked })} />
          {ct('contacts.isActive')}
        </label>
      ) : null}
    </ChangeDialog>
  )
}
