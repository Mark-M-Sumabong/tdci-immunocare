import { DetailPanel } from '../../components/DetailPanel.tsx'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../components/feedback/StatusBadge.tsx'
import { InitialsAvatar } from '../../components/layout/EntitySummaryStrip.tsx'
import { appPaths } from '../../routes/appRoute.ts'
import { formatDate } from '../../utils/format.ts'
import { followLink } from '../medical-requests/list/followLink.ts'
import { crewInitials } from '../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../medical-requests/tracking/hub/useKept.ts'
import { daysText } from '../workforce-readiness/workforceText.ts'
import type { CertificateRights } from './certificateRights.ts'
import { RenewalCell } from './CertificateTable.tsx'
import { codeText, pt, requestText, requirementText, STATUS_TONES } from './certificateText.ts'
import type { CertificateServices } from './services/index.ts'
import type { Certificate, CertificateCrew, CertificatePanelData } from './types.ts'

type CertificatePanelProps = {
  crewId: number
  /** From the list, shown while the panel loads; null when the crew member isn't on the page. */
  crew: CertificateCrew | null
  rights: CertificateRights
  service: Pick<CertificateServices, 'crew'>
  onClose: () => void
  /** Starts the medical request that gives this certificate (P-3). */
  onRequest: (crewId: number, certificateType: string) => void
}

/** One crew member's certificates. Give it a key: one person's answer never stands under another's name. */
export function CertificatePanel({ crewId, crew: listed, rights, service, onClose, onRequest }: CertificatePanelProps) {
  const { value, busy, error, retry } = useKept('crew', (signal) => service.crew(crewId, signal))
  const crew = value?.crew ?? listed
  return (
    <DetailPanel
      title={crew?.name ?? pt('panel.title')}
      onClose={onClose}
      closeLabel={pt('panel.close')}
      className="hub__preview"
      actions={crew ? <PanelActions crew={crew} rights={rights} /> : undefined}
    >
      {crew ? (
        <section className="hub__preview-crew">
          <InitialsAvatar initials={crewInitials(crew.name)} size={44} />
          <div className="hub__stack">
            <span className="hub__muted">{pt('panel.crewId', { id: crew.employeeNumber })}</span>
            <span>{crew.position}</span>
            {crew.vessel ? <span className="hub__muted">{crew.vessel.name}</span> : null}
          </div>
        </section>
      ) : null}
      <div className="hub__preview-sections" aria-busy={busy}>
        {error ? (
          <InfoCallout tone="danger">
            <p>{pt('panel.loadFailed', { message: error })}</p>
            <button type="button" className="button button--small" onClick={retry}>
              {pt('retry')}
            </button>
          </InfoCallout>
        ) : !value ? (
          <p role="status">{pt('panel.loading')}</p>
        ) : (
          <PanelSections view={value} rights={rights} onRequest={(type) => onRequest(crewId, type)} />
        )}
      </div>
    </DetailPanel>
  )
}

/** Only what this user may do. A request is asked for beside its certificate, which decides its purpose. */
export function PanelActions({ crew, rights }: { crew: CertificateCrew; rights: CertificateRights }) {
  if (!rights.viewRecord) return null
  const recordPath = appPaths.crewRecordInList(crew.crewId, crew.employeeNumber)
  const uploadPath = appPaths.crewRecordNew({ mode: 'certificates', crewId: crew.crewId })
  return (
    <>
      <a className="button" href={recordPath} onClick={(event) => followLink(event, recordPath)}>
        {pt('panel.openRecord')}
      </a>
      {rights.upload ? (
        <a className="button" href={uploadPath} onClick={(event) => followLink(event, uploadPath)}>
          {pt('panel.upload')}
        </a>
      ) : null}
    </>
  )
}

export function PanelSections({ view, rights, onRequest }: { view: CertificatePanelData; rights: CertificateRights; onRequest: (type: string) => void }) {
  const { joining } = view.crew
  return (
    <>
      <section className="workforce__section">
        <h3>{pt('panel.joining')}</h3>
        <p className="hub__note">
          {joining ? pt('panel.joiningOf', { vessel: joining.vessel.name, date: formatDate(joining.date), days: daysText(joining.daysToJoining) }) : pt('panel.noJoining')}
        </p>
      </section>
      <section className="workforce__section">
        <h3>{pt('panel.certificates')}</h3>
        {view.certificates.length === 0 ? (
          <p className="hub__note">{pt('panel.noCertificates')}</p>
        ) : (
          <ul className="hub__preview-list">
            {view.certificates.map((certificate, index) => (
              // The list is only ever shown whole, as sent.
              <li key={index}>
                <CertificateItem certificate={certificate} canRequest={rights.createRequest && certificate.canRequest} onRequest={onRequest} />
                <StatusBadge label={codeText('status', certificate.status)} tone={STATUS_TONES[certificate.status] ?? 'neutral'} />
              </li>
            ))}
          </ul>
        )}
        {rights.viewRecord ? null : <p className="hub__muted peme__only-required">{pt('panel.onlyRequired')}</p>}
      </section>
    </>
  )
}

function CertificateItem({ certificate, canRequest, onRequest }: { certificate: Certificate; canRequest: boolean; onRequest: (type: string) => void }) {
  const { type, name, renewal, request } = certificate
  const underWay = renewal !== null && renewal !== 'not-started'
  const action = requestText(certificate)
  return (
    <span className="hub__stack">
      <span className="hub__strong">{name}</span>
      <span className="hub__muted">{detail(certificate)}</span>
      {underWay ? <RenewalCell certificate={certificate} /> : null}
      {underWay && !request ? <span className="hub__muted">{pt('panel.hiddenRequest')}</span> : null}
      {canRequest ? (
        <button type="button" className="button button--small peme__request" aria-label={pt('panel.requestFor', { action, certificate: name })} onClick={() => onRequest(type)}>
          {action}
        </button>
      ) : null}
    </span>
  )
}

/** Its dates, and whether it counts. */
function detail(certificate: Certificate): string {
  const { issuedOn, expiresOn, daysLeft, status, required, critical } = certificate
  return [
    issuedOn ? pt('panel.issued', { date: formatDate(issuedOn) }) : null,
    expiresOn ? pt('panel.expires', { date: formatDate(expiresOn) }) : status === 'missing' ? null : pt('panel.noExpiry'),
    daysLeft === null ? null : daysText(daysLeft),
    required && !critical ? pt('panel.supporting') : requirementText(certificate),
  ]
    .filter(Boolean)
    .join(' · ')
}
