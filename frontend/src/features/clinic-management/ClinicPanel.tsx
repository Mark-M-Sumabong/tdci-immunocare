import type { ReactNode } from 'react'
import { ContactLinks } from '../../components/feedback/ContactLinks.tsx'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../components/feedback/StatusBadge.tsx'
import { DetailPanel } from '../../components/DetailPanel.tsx'
import { formatDate } from '../../utils/format.ts'
import { useKept } from '../medical-requests/tracking/hub/useKept.ts'
import { ATTENTION_TONES, codeText, counted, ct, hoursText, nextOpenText, STATUS_TONES, weekdayOf } from './clinicText.ts'
import type { ClinicServices } from './services/index.ts'
import type { ClinicAttention, ClinicDetail, ClinicRow } from './types.ts'

/** How many closures to come are listed. */
const CLOSURES = 5

type ClinicPanelProps = {
  clinicId: number
  /** The list's row, shown while the panel loads; null when the clinic isn't on the page. */
  row: ClinicRow | null
  service: Pick<ClinicServices, 'clinic'>
  onClose: () => void
}

/** One clinic, beside the list on wide screens and a drawer on small ones. Give it a key: one clinic's answer never stands under another's name. */
export function ClinicPanel({ clinicId, row, service, onClose }: ClinicPanelProps) {
  const { value, busy, error, retry } = useKept('clinic', (signal) => service.clinic(clinicId, signal))
  const clinic = value?.clinic ?? row
  return (
    <DetailPanel title={clinic?.name ?? ct('panel.title')} subtitle={clinic?.city} onClose={onClose} closeLabel={ct('panel.close')} className="hub__preview">
      {clinic ? <StatusBadge label={codeText('status', clinic.status)} tone={STATUS_TONES[clinic.status] ?? 'neutral'} /> : null}
      <div className="hub__preview-sections" aria-busy={busy}>
        {error ? (
          <InfoCallout tone="danger">
            <p>{ct('panel.loadFailed', { message: error })}</p>
            <button type="button" className="button button--small" onClick={retry}>
              {ct('retry')}
            </button>
          </InfoCallout>
        ) : !value ? (
          <p role="status">{ct('panel.loading')}</p>
        ) : (
          <ClinicPanelSections detail={value} />
        )}
      </div>
    </DetailPanel>
  )
}

export function ClinicPanelSections({ detail }: { detail: ClinicDetail }) {
  const { clinic, today, closures } = detail
  const contacts = detail.contacts.filter((contact) => contact.isActive)
  // A closure keeps its weekday's hours, but nobody is seen that day.
  const closedToday = closures.some((closure) => closure.date === today)
  return (
    <>
      <Section title={ct('panel.attention')}>
        {clinic.attention.length === 0 ? (
          <p className="hub__note">{ct('panel.noAttention')}</p>
        ) : (
          <ul className="hub__preview-list">
            {clinic.attention.map((code) => (
              <li key={code}>
                <StatusBadge label={codeText('attention', code)} tone={ATTENTION_TONES[code] ?? 'warning'} />
                {attentionDetail(code, detail)}
              </li>
            ))}
          </ul>
        )}
      </Section>
      <Section title={ct('panel.contact')}>
        {detail.address ? <p className="hub__note">{detail.address}</p> : null}
        <Reach name={clinic.name} phone={detail.phone} email={detail.email} />
        {!detail.address && !detail.phone && !detail.email ? <p className="hub__note">{ct('panel.noContact')}</p> : null}
        {contacts.length > 0 ? (
          <ul className="hub__preview-list">
            {contacts.map((contact) => (
              <li key={contact.id}>
                <span className="hub__stack">
                  <span className="hub__strong">{contact.name}</span>
                  {contact.title ? <span className="hub__muted">{contact.title}</span> : null}
                  <Reach name={contact.name} phone={contact.phone} email={contact.email} />
                </span>
              </li>
            ))}
          </ul>
        ) : null}
      </Section>
      <Section title={ct('panel.schedule')}>
        <dl className="hub__preview-facts">
          <Fact label={ct('panel.today')}>{closedToday ? ct('hours.closed') : hoursText(detail.hours, weekdayOf(today))}</Fact>
          <Fact label={ct('table.columns.nextOpen')}>{nextOpenText(clinic)}</Fact>
          <Fact label={ct('panel.timeZone')}>{detail.timeZoneId}</Fact>
          <Fact label={ct('panel.contractUntil')}>{clinic.contractUntil ? formatDate(clinic.contractUntil) : ct('panel.noContract')}</Fact>
        </dl>
      </Section>
      <Section title={ct('panel.closures')}>
        {closures.length === 0 ? (
          <p className="hub__note">{ct('panel.noClosures')}</p>
        ) : (
          <>
            <ul className="hub__preview-list">
              {closures.slice(0, CLOSURES).map((closure) => (
                <li key={closure.id}>
                  <span className="hub__stack">
                    <span>{formatDate(closure.date)}</span>
                    {closure.reason ? <span className="hub__muted">{closure.reason}</span> : null}
                  </span>
                </li>
              ))}
            </ul>
            {closures.length > CLOSURES ? <p className="hub__note">{counted('panel.moreClosures', closures.length - CLOSURES)}</p> : null}
          </>
        )}
      </Section>
      <Section title={ct('table.columns.services')}>
        <p className="hub__note">{clinic.services.length > 0 ? clinic.services.map((service) => service.name).join(', ') : ct('none')}</p>
      </Section>
    </>
  )
}

/** How many appointments, or until when, where the panel knows it. */
function attentionDetail(code: ClinicAttention, { clinic, affectedAppointments }: ClinicDetail): ReactNode {
  const text =
    code === 'appointments-affected'
      ? counted('panel.affected', affectedAppointments)
      : code === 'accreditation-expired' || code === 'accreditation-expiring'
        ? clinic.accreditations
            .filter((accreditation) => `accreditation-${accreditation.status}` === code)
            .map(({ name, expiresOn }) => (expiresOn ? ct('panel.validUntil', { name, date: formatDate(expiresOn) }) : name))
            .join(', ')
        : code === 'contract-expiring' && clinic.contractUntil
          ? ct('panel.until', { date: formatDate(clinic.contractUntil) })
          : ''
  return text ? <span className="hub__muted">{text}</span> : null
}

function Reach({ name, phone, email }: { name: string; phone: string | null; email: string | null }) {
  return (
    <ContactLinks
      phone={phone}
      email={email}
      callLabel={(number) => ct('panel.call', { name, number })}
      emailLabel={(address) => ct('panel.email', { name, address })}
    />
  )
}

function Fact({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="workforce__fact">
      <dt>{label}</dt>
      <dd>{children}</dd>
    </div>
  )
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="workforce__section">
      <h3>{title}</h3>
      {children}
    </section>
  )
}
