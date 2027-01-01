import type { ReactNode } from 'react'
import { ContactLinks } from '../../components/feedback/ContactLinks.tsx'
import { StatusBadge } from '../../components/feedback/StatusBadge.tsx'
import { formatDate } from '../../utils/format.ts'
import { ATTENTION_TONES, codeText, counted, ct } from './clinicText.ts'
import type { ClinicAttention, ClinicDetail } from './types.ts'

// What the side panel and the clinic's own page both show.

/** What needs attention, most urgent first. */
export function AttentionList({ detail }: { detail: ClinicDetail }) {
  const { attention } = detail.clinic
  return attention.length === 0 ? (
    <p className="hub__note">{ct('panel.noAttention')}</p>
  ) : (
    <ul className="hub__preview-list">
      {attention.map((code) => (
        <li key={code}>
          <StatusBadge label={codeText('attention', code)} tone={ATTENTION_TONES[code] ?? 'warning'} />
          {attentionDetail(code, detail)}
        </li>
      ))}
    </ul>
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

/** A phone number and an email address as links. */
export function Reach({ name, phone, email }: { name: string; phone: string | null; email: string | null }) {
  return (
    <ContactLinks
      phone={phone}
      email={email}
      callLabel={(number) => ct('panel.call', { name, number })}
      emailLabel={(address) => ct('panel.email', { name, address })}
    />
  )
}
