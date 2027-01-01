import { useRef, useState } from 'react'
import { FieldLabel, FieldMessages } from '../../components/form/FieldMessages.tsx'
import { describedBy, useFieldIds } from '../../components/form/fieldIds.ts'
import { SelectField } from '../../components/form/SelectField.tsx'
import { TextField } from '../../components/form/TextField.tsx'
import { FormDialog } from '../../components/FormDialog.tsx'
import type { NamedReference } from './addClinic.ts'
import { addProblem, checkNewClinic, newClinicInput, timeZones, type AddProblem, type NewClinicForm } from './addClinic.ts'
import { ct } from './clinicText.ts'
import type { ClinicServices } from './services/index.ts'
import { closedWeek } from './weekForm.ts'
import { WeekHoursField } from './WeekHoursField.tsx'

type AddClinicDialogProps = {
  /** Every service a clinic can be given. */
  serviceTypes: readonly NamedReference[]
  service: Pick<ClinicServices, 'create'>
  onClose: () => void
  onAdded: (clinicId: number, name: string) => void
  /** An earlier attempt may have been saved: the list has the answer. */
  onUnsure: () => void
}

const ZONES = timeZones().map((zone) => ({ value: zone, label: zone.replaceAll('_', ' ') }))

/** A new clinic (section 5.2). It starts as not accredited, so nobody books it before it is ready. */
export function AddClinicDialog({ serviceTypes, service, onClose, onAdded, onUnsure }: AddClinicDialogProps) {
  const [form, setForm] = useState<NewClinicForm>(() => ({ name: '', city: '', timeZoneId: 'Asia/Manila', serviceTypeIds: [], week: closedWeek() }))
  const [busy, setBusy] = useState(false)
  const [problem, setProblem] = useState<AddProblem>({ fields: {}, text: null })
  // Kept only while the last attempt got no answer, so trying again never adds the clinic twice.
  const key = useRef<string | null>(null)
  const change = (patch: Partial<NewClinicForm>) => setForm((current) => ({ ...current, ...patch }))

  const save = async () => {
    const fields = checkNewClinic(form)
    setProblem({ fields, text: null })
    if (Object.keys(fields).length > 0) return
    setBusy(true)
    key.current ??= crypto.randomUUID()
    try {
      const { clinicId } = await service.create(newClinicInput(form), key.current)
      onAdded(clinicId, form.name.trim())
    } catch (error) {
      const { keepKey, unsure, ...shown } = addProblem(error)
      if (!keepKey) key.current = null
      if (unsure) onUnsure()
      setProblem(shown)
      setBusy(false)
    }
  }

  const { fields } = problem
  return (
    <FormDialog
      title={ct('add.title')}
      description={ct('add.text')}
      submitLabel={ct('add.save')}
      cancelLabel={ct('add.cancel')}
      busyLabel={ct('add.busy')}
      busy={busy}
      error={problem.text}
      size="wide"
      onClose={onClose}
      onSubmit={() => void save()}
    >
      <div className="clinics__form-row">
        <TextField label={ct('add.name')} value={form.name} maxLength={150} required disabled={busy} error={fields.name} onChange={(name) => change({ name })} />
        <TextField label={ct('add.city')} value={form.city} maxLength={100} required disabled={busy} error={fields.city} onChange={(city) => change({ city })} />
        <SelectField
          label={ct('add.timeZone')}
          options={ZONES}
          value={form.timeZoneId}
          required
          disabled={busy}
          hint={ct('add.timeZoneHint')}
          error={fields.timeZoneId}
          onChange={(timeZoneId) => change({ timeZoneId })}
        />
      </div>
      <ServicesField serviceTypes={serviceTypes} chosen={form.serviceTypeIds} disabled={busy} error={fields.serviceTypeIds} onChange={(serviceTypeIds) => change({ serviceTypeIds })} />
      <WeekHoursField week={form.week} disabled={busy} error={fields.hours} onChange={(week) => change({ week })} />
    </FormDialog>
  )
}

type ServicesFieldProps = { serviceTypes: readonly NamedReference[]; chosen: readonly number[]; onChange: (ids: number[]) => void; error?: string; disabled?: boolean }

function ServicesField({ serviceTypes, chosen, onChange, error, disabled }: ServicesFieldProps) {
  const ids = useFieldIds(undefined)
  return (
    <div className="field" role="group" aria-labelledby={ids.label} aria-describedby={describedBy(ids, undefined, error)}>
      <FieldLabel ids={ids} asText>
        {ct('add.services')}
      </FieldLabel>
      <div className="clinics__services">
        {serviceTypes.map(({ id, name }) => (
          <label key={id}>
            <input
              type="checkbox"
              checked={chosen.includes(id)}
              disabled={disabled}
              onChange={(event) => onChange(event.target.checked ? [...chosen, id] : chosen.filter((other) => other !== id))}
            />
            {name}
          </label>
        ))}
      </div>
      <FieldMessages ids={ids} error={error} />
    </div>
  )
}
