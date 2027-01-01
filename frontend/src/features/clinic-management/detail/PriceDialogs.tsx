import { useState } from 'react'
import { SelectableCardGroup } from '../../../components/form/SelectableCardGroup.tsx'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { TextField } from '../../../components/form/TextField.tsx'
import { formatDate } from '../../../utils/format.ts'
import { formatMoney } from '../../../utils/money.ts'
import { codeText, ct } from '../clinicText.ts'
import { ServicesField } from '../ServicesField.tsx'
import { PRICE_KINDS, type ClinicPriceItem, type PriceablePackage } from '../types.ts'
import { ChangeDialog, type ChangeDialogProps } from './ChangeDialog.tsx'
import { missingPrice, missingVersion, PRICE_FIELDS, priceInput, priceState, priceText, type PriceForm } from './priceForms.ts'
import { useClinicChange } from './useClinicChange.ts'

/** A new item: a bundle of a package, or a single price of one thing it includes. */
export function AddPriceDialog({ packages, detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps & { packages: readonly PriceablePackage[] }) {
  const [form, setForm] = useState<PriceForm>({ code: '', name: '', kind: null, packageId: '', inclusionIds: [], price: '', from: detail.today })
  const change = useClinicChange({ version: detail.version, fields: PRICE_FIELDS, onSaved: () => onSaved(ct('prices.added', { name: form.name.trim() })), onOutdated })
  const { busy, fields } = change
  const set = (patch: Partial<PriceForm>) => setForm((current) => ({ ...current, ...patch }))
  const inclusions = packages.find(({ id }) => String(id) === form.packageId)?.inclusions ?? []
  return (
    <ChangeDialog
      title={ct('prices.add')}
      description={ct('prices.addText')}
      size="wide"
      change={change}
      onClose={onClose}
      onSubmit={() =>
        void change.submit({
          missing: missingPrice(form),
          send: ({ version, key }) => service.addPrice(detail.clinic.id, { ...priceInput(form), version }, key),
        })
      }
    >
      <SelectField
        label={ct('prices.columns.package')}
        placeholder={ct('prices.choosePackage')}
        options={packages.map(({ id, name }) => ({ value: String(id), label: name }))}
        value={form.packageId}
        required
        disabled={busy}
        error={fields.packageId}
        onChange={(packageId) => set({ packageId, inclusionIds: [] })}
      />
      <SelectableCardGroup
        name="price-kind"
        label={ct('prices.kindLabel')}
        columns={2}
        options={PRICE_KINDS.map((kind) => ({ value: kind, label: codeText('prices.kind', kind), description: ct(`prices.kindText.${kind}`) }))}
        value={form.kind}
        required
        disabled={busy}
        error={fields.kind}
        onChange={(kind) => set({ kind, inclusionIds: [] })}
      />
      {form.packageId && form.kind === 'bundle' ? (
        <ServicesField
          label={ct('prices.covers')}
          serviceTypes={inclusions}
          chosen={form.inclusionIds}
          disabled={busy}
          error={fields.inclusionIds}
          onChange={(inclusionIds) => set({ inclusionIds })}
        />
      ) : form.packageId && form.kind ? (
        <SelectField
          label={ct('prices.covers')}
          placeholder={ct('prices.chooseInclusion')}
          options={inclusions.map(({ id, name }) => ({ value: String(id), label: name }))}
          value={String(form.inclusionIds[0] ?? '')}
          required
          disabled={busy}
          error={fields.inclusionIds}
          onChange={(id) => set({ inclusionIds: id ? [Number(id)] : [] })}
        />
      ) : null}
      <div className="clinics__form-row clinic-form-row--two">
        <TextField
          label={ct('prices.code')}
          value={form.code}
          maxLength={40}
          required
          disabled={busy}
          hint={ct('prices.codeHint')}
          error={fields.itemCode}
          onChange={(code) => set({ code: code.toUpperCase() })}
        />
        <TextField label={ct('prices.name')} value={form.name} maxLength={150} required disabled={busy} error={fields.itemName} onChange={(name) => set({ name })} />
        <TextField label={ct('prices.price')} value={form.price} maxLength={12} required disabled={busy} hint={ct('prices.priceHint')} error={fields.price} onChange={(price) => set({ price })} />
        <TextField label={ct('prices.from')} type="date" value={form.from} min={detail.today} required disabled={busy} error={fields.from} onChange={(from) => set({ from })} />
      </div>
    </ChangeDialog>
  )
}

/** The next price from a date. The one before ends that day, and nothing approved changes. */
export function ChangePriceDialog({ item, detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps & { item: ClinicPriceItem }) {
  const [form, setForm] = useState({ price: '', from: '' })
  const change = useClinicChange({ version: detail.version, fields: ['price', 'from'], onSaved: () => onSaved(ct('prices.changed', { name: item.name })), onOutdated })
  const { busy, fields } = change
  const { current } = priceState(item)
  const set = (patch: Partial<typeof form>) => setForm((before) => ({ ...before, ...patch }))
  return (
    <ChangeDialog
      title={ct(current ? 'prices.change' : 'prices.again')}
      description={
        <>
          <p>{current ? ct('prices.now', { name: item.name, price: formatMoney({ amount: current.price, currency: current.currency }) }) : item.name}</p>
          <p>{ct(current ? 'prices.changeText' : 'prices.againText')}</p>
        </>
      }
      change={change}
      onClose={onClose}
      onSubmit={() =>
        void change.submit({
          missing: missingVersion(form),
          send: ({ version, key }) => service.changePrice(detail.clinic.id, item.versions[0].id, { price: priceText(form.price), from: form.from, version }, key),
        })
      }
    >
      <TextField label={ct('prices.newPrice')} value={form.price} maxLength={12} required disabled={busy} hint={ct('prices.priceHint')} error={fields.price} onChange={(price) => set({ price })} />
      <TextField label={ct('prices.from')} type="date" value={form.from} min={detail.today} required disabled={busy} error={fields.from} onChange={(from) => set({ from })} />
    </ChangeDialog>
  )
}

/** Stops offering an item from a date. */
export function EndPriceDialog({ item, detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps & { item: ClinicPriceItem }) {
  const [from, setFrom] = useState('')
  const change = useClinicChange({ version: detail.version, fields: ['from'], onSaved: () => onSaved(ct('prices.ended', { name: item.name, date: formatDate(from) })), onOutdated })
  return (
    <ChangeDialog
      title={ct('prices.end')}
      description={ct('prices.endText', { name: item.name })}
      submitLabel={ct('prices.end')}
      change={change}
      onClose={onClose}
      onSubmit={() =>
        void change.submit({
          missing: from ? {} : { from: ct('prices.chooseDate') },
          send: ({ version }) => service.endPrice(detail.clinic.id, item.versions[0].id, { from, version }),
        })
      }
    >
      <TextField label={ct('prices.endFrom')} type="date" value={from} min={detail.today} required disabled={change.busy} error={change.fields.from} onChange={setFrom} />
    </ChangeDialog>
  )
}

/** Takes back the price that hasn't started. */
export function WithdrawPriceDialog({ item, detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps & { item: ClinicPriceItem }) {
  const { upcoming, current } = priceState(item)
  const change = useClinicChange({ version: detail.version, fields: [], onSaved: () => onSaved(ct('prices.withdrawn', { name: item.name })), onOutdated })
  return (
    <ChangeDialog
      title={ct('prices.withdraw')}
      description={ct(current ? 'prices.withdrawText' : 'prices.withdrawOnlyText', {
        name: item.name,
        price: upcoming ? formatMoney({ amount: upcoming.price, currency: upcoming.currency }) : '',
        date: upcoming ? formatDate(upcoming.from) : '',
      })}
      submitLabel={ct('prices.withdraw')}
      change={change}
      onClose={onClose}
      onSubmit={() => void change.submit({ send: ({ version }) => service.withdrawPrice(detail.clinic.id, item.versions[0].id, { version }) })}
    />
  )
}
