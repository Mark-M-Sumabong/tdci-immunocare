import { useState } from 'react'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge, type StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import { TextareaWithCounter } from '../../../components/form/TextareaWithCounter.tsx'
import { TextField } from '../../../components/form/TextField.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { formatDate } from '../../../utils/format.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import { codeText, ct } from '../clinicText.ts'
import type { ClinicContract, ContractStatus } from '../types.ts'
import { ChangeDialog, type ChangeDialogProps } from './ChangeDialog.tsx'
import { CardAction, type ClinicTabProps } from './clinicTab.tsx'
import { canEnd, CONTRACT_FIELDS, contractInput, missingContract, nextContract, type ContractForm } from './priceForms.ts'
import { useClinicChange } from './useClinicChange.ts'

const CONTRACT_TONES: Record<ContractStatus, StatusTone> = { current: 'success', upcoming: 'info', past: 'neutral', 'called-off': 'neutral' }

/** The contract in force, the next one and the earlier ones, newest first. Its file isn't kept here. */
export function ContractsTab({ detail, canManage, busy, service, onSaved, onOutdated }: ClinicTabProps) {
  const { id } = detail.clinic
  const [editing, setEditing] = useState<'add' | ClinicContract | null>(null)
  const { value, error, retry } = useKept(`contracts ${detail.version}`, (signal) => service.contracts(id, signal))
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
  return (
    <Panel
      title={ct('contracts.title')}
      action={canManage ? <CardAction label={ct('contracts.add')} text={ct('contracts.add')} disabled={busy || !value} onClick={() => setEditing('add')} /> : undefined}
    >
      <p className="hub__note clinic__intro">{ct('contracts.text')}</p>
      {error ? (
        <InfoCallout tone="danger" title={ct('contracts.loadFailed')}>
          <p>{error}</p>
          <button type="button" className="button button--small" onClick={retry}>
            {ct('retry')}
          </button>
        </InfoCallout>
      ) : !value ? (
        <p role="status">{ct('contracts.loading')}</p>
      ) : (
        <ContractList contracts={value.items} today={detail.today} busy={busy} onEnd={canManage ? setEditing : undefined} />
      )}
      {editing === 'add' && value ? <AddContractDialog {...dialog} contracts={value.items} /> : editing && editing !== 'add' ? <EndContractDialog {...dialog} contract={editing} /> : null}
    </Panel>
  )
}

/** Without `onEnd` the list is only read. */
export function ContractList({ contracts, today, busy, onEnd }: { contracts: readonly ClinicContract[]; today: string; busy: boolean; onEnd?: (contract: ClinicContract) => void }) {
  if (contracts.length === 0) return <p className="hub__note">{ct('contracts.none')}</p>
  return (
    <ul className="hub__preview-list clinic__contracts">
      {contracts.map((contract) => (
        <li key={contract.id}>
          <span className="hub__stack">
            <span className="hub__strong">{contract.reference}</span>
            <span>{ct('prices.fromTo', { from: formatDate(contract.startsOn), to: formatDate(contract.endsOn) })}</span>
            {contract.notes ? <span className="hub__muted">{contract.notes}</span> : null}
            {contract.endedOn ? (
              <span className="hub__muted">
                {contract.status === 'called-off'
                  ? ct('contracts.calledOff', { reason: contract.endReason })
                  : ct('contracts.endedEarly', { date: formatDate(contract.endedOn), reason: contract.endReason })}
              </span>
            ) : null}
          </span>
          <span className="clinic__row-actions">
            <StatusBadge label={codeText('contracts.status', contract.status)} tone={CONTRACT_TONES[contract.status] ?? 'neutral'} />
            {onEnd && canEnd(contract, today) ? (
              <CardAction
                text={ct(contract.status === 'upcoming' ? 'contracts.callOff' : 'contracts.end')}
                label={ct('contracts.endOne', { action: ct(contract.status === 'upcoming' ? 'contracts.callOff' : 'contracts.end'), reference: contract.reference })}
                disabled={busy}
                onClick={() => onEnd(contract)}
              />
            ) : null}
          </span>
        </li>
      ))}
    </ul>
  )
}

/** A first contract, or a renewal. */
function AddContractDialog({ contracts, detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps & { contracts: readonly ClinicContract[] }) {
  const [form, setForm] = useState(() => nextContract(contracts, detail.today))
  const change = useClinicChange({ version: detail.version, fields: CONTRACT_FIELDS, onSaved: () => onSaved(ct('contracts.saved', { reference: form.reference.trim() })), onOutdated })
  const { busy, fields } = change
  const set = (patch: Partial<ContractForm>) => setForm((current) => ({ ...current, ...patch }))
  return (
    <ChangeDialog
      title={ct('contracts.add')}
      description={ct('contracts.addText')}
      change={change}
      onClose={onClose}
      onSubmit={() =>
        void change.submit({
          missing: missingContract(form),
          send: ({ version, key }) => service.addContract(detail.clinic.id, { ...contractInput(form), version }, key),
        })
      }
    >
      <TextField
        label={ct('contracts.reference')}
        value={form.reference}
        maxLength={60}
        required
        disabled={busy}
        hint={ct('contracts.referenceHint')}
        error={fields.reference}
        onChange={(reference) => set({ reference })}
      />
      <div className="clinics__form-row clinic-form-row--two">
        <TextField label={ct('contracts.startsOn')} type="date" value={form.startsOn} required disabled={busy} error={fields.startsOn} onChange={(startsOn) => set({ startsOn })} />
        <TextField
          label={ct('contracts.endsOn')}
          type="date"
          value={form.endsOn}
          min={form.startsOn || undefined}
          required
          disabled={busy}
          error={fields.endsOn}
          onChange={(endsOn) => set({ endsOn })}
        />
      </div>
      <TextareaWithCounter
        label={ct('contracts.notes')}
        value={form.notes}
        maxLength={500}
        rows={3}
        disabled={busy}
        hint={ct('contracts.notesHint')}
        error={fields.notes}
        onChange={(notes) => set({ notes })}
      />
    </ChangeDialog>
  )
}

/** Ends the contract in force early, or calls off one that hasn't begun. */
function EndContractDialog({ contract, detail, service, onClose, onSaved, onOutdated }: ChangeDialogProps & { contract: ClinicContract }) {
  const begun = contract.status !== 'upcoming'
  const [form, setForm] = useState({ endedOn: '', reason: '' })
  const change = useClinicChange({
    version: detail.version,
    fields: ['endedOn', 'reason'],
    onSaved: () => onSaved(ct(begun ? 'contracts.endSaved' : 'contracts.callOffSaved', { reference: contract.reference })),
    onOutdated,
  })
  const { busy, fields } = change
  const label = ct(begun ? 'contracts.end' : 'contracts.callOff')
  return (
    <ChangeDialog
      title={label}
      description={ct(begun ? 'contracts.endText' : 'contracts.callOffText', { reference: contract.reference })}
      submitLabel={label}
      change={change}
      onClose={onClose}
      onSubmit={() =>
        void change.submit({
          missing: { ...(begun && !form.endedOn ? { endedOn: ct('prices.chooseDate') } : {}), ...(form.reason.trim() ? {} : { reason: ct('statusChange.enterReason') }) },
          send: ({ version }) => service.endContract(detail.clinic.id, contract.id, { endedOn: form.endedOn || null, reason: form.reason.trim(), version }),
        })
      }
    >
      {begun ? (
        <TextField
          label={ct('contracts.newLastDay')}
          type="date"
          value={form.endedOn}
          min={detail.today}
          max={contract.endsOn}
          required
          disabled={busy}
          error={fields.endedOn}
          onChange={(endedOn) => setForm({ ...form, endedOn })}
        />
      ) : null}
      <TextareaWithCounter label={ct('statusChange.reason')} value={form.reason} maxLength={300} rows={3} required disabled={busy} error={fields.reason} onChange={(reason) => setForm({ ...form, reason })} />
    </ChangeDialog>
  )
}
