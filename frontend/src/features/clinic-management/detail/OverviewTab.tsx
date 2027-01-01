import { useState } from 'react'
import { StatusBadge, type StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import { KeyValueList } from '../../../components/layout/KeyValueCard.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { appPaths } from '../../../routes/appRoute.ts'
import { formatDate } from '../../../utils/format.ts'
import { formatMoment } from '../../medical-requests/create/format.ts'
import { followLink } from '../../medical-requests/list/followLink.ts'
import { AttentionList, Reach } from '../ClinicParts.tsx'
import { codeText, counted, ct, nextOpenText, STATUS_TONES } from '../clinicText.ts'
import type { ClinicPerson } from '../types.ts'
import { CardAction, type ClinicTabProps } from './clinicTab.tsx'
import { AccreditationsDialog, ContactDialog, DetailsDialog, ServicesDialog, StatusDialog } from './OverviewDialogs.tsx'

type Editing = 'details' | 'status' | 'accreditations' | 'services' | { contact: ClinicPerson | null }

const ACCREDITATION_TONES: Record<string, StatusTone> = { valid: 'success', expiring: 'warning', expired: 'danger' }

/** Details, status, accreditations, services and contacts. */
export function OverviewTab({ detail, canManage, busy, service, onSaved, onOutdated }: ClinicTabProps) {
  const [editing, setEditing] = useState<Editing | null>(null)
  const { clinic, contacts, statusChanges } = detail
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
  const edit = (what: Editing, label: string, text?: string) =>
    canManage ? <CardAction label={label} text={text} disabled={busy} onClick={() => setEditing(what)} /> : undefined
  const affected = appPaths.clinic(clinic.id, 'appointments', true)
  return (
    <div className="clinic__cards">
      <Panel title={ct('details.title')} action={edit('details', ct('details.edit'))}>
        <KeyValueList
          emptyValue={ct('none')}
          rows={[
            { id: 'address', label: ct('details.address'), value: detail.address },
            { id: 'city', label: ct('add.city'), value: clinic.city },
            { id: 'reach', label: ct('panel.contact'), value: detail.phone || detail.email ? <Reach name={clinic.name} phone={detail.phone} email={detail.email} /> : null },
            { id: 'zone', label: ct('add.timeZone'), value: detail.timeZoneId },
            { id: 'next', label: ct('table.columns.nextOpen'), value: nextOpenText(clinic) },
            { id: 'contract', label: ct('panel.contractUntil'), value: clinic.contractUntil ? formatDate(clinic.contractUntil) : ct('panel.noContract') },
          ]}
        />
      </Panel>
      <Panel title={ct('panel.attention')}>
        <AttentionList detail={detail} />
        {detail.affectedAppointments > 0 ? (
          <div className="panel-footer">
            <a className="panel-link" href={affected} onClick={(event) => followLink(event, affected)}>
              {counted('appointments.showAffected', detail.affectedAppointments)}
            </a>
          </div>
        ) : null}
      </Panel>
      <Panel title={ct('statusChange.title')} action={edit('status', ct('statusChange.change'), ct('statusChange.short'))}>
        <p className="clinic__status">
          <StatusBadge label={codeText('status', clinic.status)} tone={STATUS_TONES[clinic.status] ?? 'neutral'} />
          <span className="hub__note">{ct(`statusChange.means.${clinic.status}`)}</span>
        </p>
        {statusChanges.length > 0 ? (
          <>
            <h3 className="clinic__subtitle">{ct('statusChange.history')}</h3>
            <ul className="hub__preview-list">
              {statusChanges.map((change) => (
                <li key={change.at}>
                  <span className="hub__stack">
                    <span className="hub__strong">{ct('statusChange.fromTo', { from: codeText('status', change.from), to: codeText('status', change.to) })}</span>
                    <span>{change.reason}</span>
                    <span className="hub__muted">{[formatMoment(change.at), change.by].filter(Boolean).join(' · ')}</span>
                  </span>
                </li>
              ))}
            </ul>
          </>
        ) : null}
      </Panel>
      <Panel title={ct('table.columns.services')} action={edit('services', ct('services.edit'))}>
        {clinic.services.length > 0 ? (
          <ul className="clinic__chips">
            {clinic.services.map(({ id, name }) => (
              <li key={id}>{name}</li>
            ))}
          </ul>
        ) : (
          <p className="hub__note">{ct('services.none')}</p>
        )}
      </Panel>
      <Panel title={ct('table.columns.accreditations')} action={edit('accreditations', ct('accreditations.edit'))}>
        {clinic.accreditations.length > 0 ? (
          <ul className="hub__preview-list">
            {clinic.accreditations.map(({ code, name, number, expiresOn, status }) => (
              <li key={code}>
                <span className="hub__stack">
                  <span className="hub__strong">{name}</span>
                  <span className="hub__muted">{[code, number].filter(Boolean).join(' · ')}</span>
                  <span className="hub__muted">{expiresOn ? ct('accreditations.until', { date: formatDate(expiresOn) }) : ct('accreditations.noDate')}</span>
                </span>
                {status ? <StatusBadge label={codeText('accreditations.status', status)} tone={ACCREDITATION_TONES[status] ?? 'neutral'} /> : null}
              </li>
            ))}
          </ul>
        ) : (
          <p className="hub__note">{ct('accreditations.none')}</p>
        )}
      </Panel>
      <Panel title={ct('contacts.heading')} action={edit({ contact: null }, ct('contacts.add'), ct('contacts.addShort'))}>
        {contacts.length > 0 ? (
          <ul className="hub__preview-list">
            {contacts.map((contact) => (
              <li key={contact.id}>
                <span className="hub__stack">
                  <span className="hub__strong">{contact.name}</span>
                  {contact.title ? <span className="hub__muted">{contact.title}</span> : null}
                  {contact.isActive ? <Reach name={contact.name} phone={contact.phone} email={contact.email} /> : <StatusBadge label={ct('contacts.inactive')} tone="neutral" />}
                </span>
                {edit({ contact }, ct('contacts.editOne', { name: contact.name }))}
              </li>
            ))}
          </ul>
        ) : (
          <p className="hub__note">{ct('contacts.none')}</p>
        )}
      </Panel>
      {editing === 'details' ? (
        <DetailsDialog {...dialog} />
      ) : editing === 'status' ? (
        <StatusDialog {...dialog} />
      ) : editing === 'accreditations' ? (
        <AccreditationsDialog {...dialog} />
      ) : editing === 'services' ? (
        <ServicesDialog {...dialog} />
      ) : editing ? (
        <ContactDialog {...dialog} contact={editing.contact} />
      ) : null}
    </div>
  )
}
