import type { ReactNode } from 'react'
import { DetailPanel } from '../../components/DetailPanel.tsx'
import { InfoCallout } from '../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../components/feedback/StatusBadge.tsx'
import { InitialsAvatar } from '../../components/layout/EntitySummaryStrip.tsx'
import { appPaths } from '../../routes/appRoute.ts'
import { formatDate } from '../../utils/format.ts'
import { followLink } from '../medical-requests/list/followLink.ts'
import { statusLabel } from '../medical-requests/statusConfig.ts'
import { crewInitials } from '../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../medical-requests/tracking/hub/useKept.ts'
import type { WorkforceServices } from './services/index.ts'
import type { WorkforceCrew, WorkforceRow } from './types.ts'
import type { WorkforceRights } from './workforceRights.ts'
import { blockerText, CERTIFICATE_TONES, codeText, daysText, JOINING_TONES, READINESS_TONES, requestActionText, wt } from './workforceText.ts'

type WorkforcePanelProps = {
  crewId: number
  /** The list's row, shown while the panel loads; null when the crew member isn't on the page. */
  row: WorkforceRow | null
  rights: WorkforceRights
  service: Pick<WorkforceServices, 'crew'>
  onClose: () => void
  /** Starts a medical request for them (W-4). */
  onRequestMedical: (crewId: number) => void
}

/** One crew member, beside the list on wide screens and a drawer on small ones. Give it a key: one person's answer never stands under another's name. */
export function WorkforcePanel({ crewId, row, rights, service, onClose, onRequestMedical }: WorkforcePanelProps) {
  const { value, busy, error, retry } = useKept('crew', (signal) => service.crew(crewId, signal))
  const crew = value?.crew ?? row
  return (
    <DetailPanel
      title={crew?.name ?? wt('panel.title')}
      onClose={onClose}
      closeLabel={wt('panel.close')}
      className="hub__preview"
      actions={crew ? <PanelActions crew={crew} rights={rights} onRequestMedical={onRequestMedical} /> : undefined}
    >
      {crew ? (
        <section className="hub__preview-crew">
          <InitialsAvatar initials={crewInitials(crew.name)} size={44} />
          <div className="hub__stack">
            <span className="hub__muted">{wt('panel.crewId', { id: crew.employeeNumber })}</span>
            <span>{crew.position}</span>
            <span className="workforce__badges">
              <span className="hub__muted">{wt('panel.today')}</span>
              <StatusBadge label={codeText('readiness', crew.readiness)} tone={READINESS_TONES[crew.readiness] ?? 'neutral'} />
            </span>
            {crew.joining ? (
              <span className="workforce__badges">
                <span className="hub__muted">{wt('panel.onJoining')}</span>
                <StatusBadge label={codeText('onJoining', crew.joining.readiness)} tone={JOINING_TONES[crew.joining.readiness] ?? 'neutral'} />
              </span>
            ) : null}
          </div>
        </section>
      ) : null}
      <div className="hub__preview-sections" aria-busy={busy}>
        {error ? (
          <InfoCallout tone="danger">
            <p>{wt('panel.loadFailed', { message: error })}</p>
            <button type="button" className="button button--small" onClick={retry}>
              {wt('retry')}
            </button>
          </InfoCallout>
        ) : !value ? (
          <p role="status">{wt('panel.loading')}</p>
        ) : (
          <PanelSections view={value} />
        )}
      </div>
    </DetailPanel>
  )
}

type PanelActionsProps = { crew: WorkforceRow; rights: WorkforceRights; onRequestMedical: (crewId: number) => void }

/** Only what this user may do. With a request already in progress, opening it comes first. */
export function PanelActions({ crew, rights, onRequestMedical }: PanelActionsProps) {
  const requestPath = crew.request ? appPaths.request(crew.request.id) : null
  const recordPath = appPaths.crewRecordInList(crew.crewId, crew.employeeNumber)
  if (!requestPath && !rights.createRequest && !rights.viewRecord) return null
  return (
    <>
      {requestPath ? (
        <a className="button button--primary" href={requestPath} onClick={(event) => followLink(event, requestPath)}>
          {wt('panel.openRequest')}
        </a>
      ) : null}
      {rights.createRequest ? (
        <button type="button" className={`button${requestPath ? '' : ' button--primary'}`} onClick={() => onRequestMedical(crew.crewId)}>
          {requestActionText(crew.mainBlocker)}
        </button>
      ) : null}
      {rights.viewRecord ? (
        <a className="button" href={recordPath} onClick={(event) => followLink(event, recordPath)}>
          {wt('panel.openRecord')}
        </a>
      ) : null}
    </>
  )
}

export function PanelSections({ view }: { view: WorkforceCrew }) {
  const { crew, coverUntil, blockers, certificates, requests } = view
  const { vessel, joining } = crew
  const facts: [string, string][] = [
    ...(vessel ? [['onboard', vessel.name] as [string, string]] : []),
    ...(joining
      ? ([
          ['joining', joining.vessel.name],
          ['joiningPosition', joining.position],
          ['joiningDate', `${formatDate(joining.date)} · ${daysText(joining.daysToJoining)}`],
        ] as [string, string][])
      : []),
    ...(coverUntil && coverUntil !== joining?.date ? [['coverUntil', formatDate(coverUntil)] as [string, string]] : []),
  ]
  return (
    <>
      <Section title={wt('panel.deployment')}>
        {facts.length === 0 ? (
          <p className="hub__note">{wt('panel.noDeployment')}</p>
        ) : (
          <dl className="hub__preview-facts">
            {facts.map(([id, value]) => (
              <div key={id} className="workforce__fact">
                <dt>{wt(`panel.${id}`)}</dt>
                <dd>{value}</dd>
              </div>
            ))}
          </dl>
        )}
      </Section>
      <Section title={wt('panel.blockers')}>
        {blockers.length === 0 ? (
          <p className="hub__note">{wt('panel.noBlockers')}</p>
        ) : (
          <ul className="hub__preview-list">
            {blockers.map((blocker) => (
              <li key={`${blocker.code}-${blocker.certificate}`}>
                <span className="hub__stack">
                  <span>{blockerText(blocker)}</span>
                  <span className="hub__muted">{codeText('actor', blocker.actor)}</span>
                </span>
              </li>
            ))}
          </ul>
        )}
      </Section>
      {blockers.length > 0 ? (
        <Section title={wt('panel.requests')}>
          {crew.progress === 'late' ? <StatusBadge label={codeText('progress', 'late')} tone="warning" /> : null}
          {requests.length > 0 ? (
            <ul className="hub__preview-list">
              {requests.map((request) => (
                <li key={request.id}>
                  <span className="hub__stack">
                    <a className="workforce__link" href={appPaths.request(request.id)} onClick={(event) => followLink(event, appPaths.request(request.id))}>
                      {request.requestNumber}
                    </a>
                    <span className="hub__muted">
                      {statusLabel(request.stage)} · {wt('table.target', { date: formatDate(request.targetDate) })}
                    </span>
                  </span>
                </li>
              ))}
            </ul>
          ) : (
            <p className="hub__note">{wt(crew.progress === 'none' ? 'panel.noRequests' : 'panel.hiddenRequest')}</p>
          )}
        </Section>
      ) : null}
      <Section title={wt('panel.certificates')}>
        {certificates.length === 0 ? (
          <p className="hub__note">{wt('panel.noCertificates')}</p>
        ) : (
          <ul className="hub__preview-list">
            {certificates.map((certificate) => (
              <li key={certificate.name}>
                <span className="hub__stack">
                  <span>{certificate.name}</span>
                  <span className="hub__muted">{certificateDetail(certificate)}</span>
                </span>
                <StatusBadge label={codeText('certificateStatus', certificate.status)} tone={CERTIFICATE_TONES[certificate.status] ?? 'neutral'} />
              </li>
            ))}
          </ul>
        )}
      </Section>
    </>
  )
}

/** Its dates, and whether it counts. */
function certificateDetail({ issuedOn, expiresOn, critical, toBeConfirmed }: WorkforceCrew['certificates'][number]): string {
  return [
    issuedOn ? wt('panel.issued', { date: formatDate(issuedOn) }) : null,
    expiresOn ? wt('panel.expires', { date: formatDate(expiresOn) }) : issuedOn ? wt('panel.noExpiry') : null,
    toBeConfirmed ? wt('panel.toBeConfirmed') : critical ? null : wt('panel.supporting'),
  ]
    .filter(Boolean)
    .join(' · ')
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="workforce__section">
      <h3>{title}</h3>
      {children}
    </section>
  )
}
