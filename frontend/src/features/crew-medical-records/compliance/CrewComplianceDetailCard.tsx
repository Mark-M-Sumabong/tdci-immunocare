import { UserRoundCheck, X } from 'lucide-react'
import { StatusBadge, type StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import { InitialsAvatar } from '../../../components/layout/EntitySummaryStrip.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { formatDate } from '../../../utils/format.ts'
import { crewInitials } from '../../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import { CERTIFICATE_TONES, codeText, MEDICAL_STATUS_TONES, percentText, rt, vesselText } from '../hub/recordsText.ts'
import type { ComplianceService } from '../services/compliance.ts'
import type { CertificateStatus, CrewRecordRow, MedicalStatus } from '../types.ts'
import { CATEGORY_TONES, ct } from './complianceText.ts'
import type { ComplianceCategory, CrewCompliance } from './types.ts'

type CrewComplianceDetailCardProps = {
  /** Null until somebody is chosen. */
  crewId: number | null
  service: Pick<ComplianceService, 'crew'>
  onClose: () => void
  onRequestRenewal?: (crewId: number) => void
}

/** One crew member's readiness and certificates. Never anything clinical: the API doesn't send it. */
export function CrewComplianceDetailCard({ crewId, service, onClose, onRequestRenewal }: CrewComplianceDetailCardProps) {
  return (
    <Panel
      title={ct('crew.title')}
      icon={<UserRoundCheck size={18} aria-hidden="true" />}
      className={crewId ? 'compliance__crew' : 'compliance__crew print-hidden'}
      action={
        crewId ? (
          <button type="button" className="button button--small print-hidden" aria-label={ct('crew.close')} onClick={onClose}>
            <X size={14} aria-hidden="true" />
          </button>
        ) : null
      }
    >
      {/* Another crew member starts empty: one person's details never stand under another's name. */}
      {crewId ? <Detail key={crewId} crewId={crewId} service={service} onRequestRenewal={onRequestRenewal} /> : <p className="hub__note">{ct('crew.choose')}</p>}
    </Panel>
  )
}

function Detail({ crewId, service, onRequestRenewal }: { crewId: number } & Pick<CrewComplianceDetailCardProps, 'service' | 'onRequestRenewal'>) {
  const { value, error, retry } = useKept('crew', (signal) => service.crew(crewId, signal))
  if (error) {
    return (
      <div role="alert">
        <p className="hub__problem">
          {ct('crew.loadFailed')}. {error}
        </p>
        <button type="button" className="button button--small" onClick={retry}>
          {rt('retry')}
        </button>
      </div>
    )
  }
  return value ? <CrewDetail crew={value} onRequestRenewal={onRequestRenewal} /> : <p role="status">{ct('crew.loading')}</p>
}

/** A code's tone; neutral for one this screen doesn't know yet. */
const toneOf = <Code extends string>(tones: Record<Code, StatusTone>, code: string): StatusTone => (Object.hasOwn(tones, code) ? tones[code as Code] : 'neutral')

export function CrewDetail({ crew, onRequestRenewal }: { crew: CrewCompliance; onRequestRenewal?: (crewId: number) => void }) {
  const none = rt('none')
  const facts: [string, string][] = [
    [ct('crew.id'), crew.employeeNumber],
    [ct('crew.vessel'), vesselText(crew.vessel as CrewRecordRow['vessel'])],
    [ct('crew.position'), crew.rank],
    [ct('crew.certificates'), ct('crew.of', { valid: crew.valid, required: crew.required })],
    [ct('crew.nextExpiry'), crew.nextExpiry ? formatDate(crew.nextExpiry) : none],
    [ct('crew.nextReview'), crew.nextReviewOn ? formatDate(crew.nextReviewOn) : ct('crew.notPlanned')],
  ]
  return (
    <>
      <div className="compliance__person">
        <InitialsAvatar initials={crewInitials(crew.name)} />
        <div>
          <p className="hub__strong">{crew.name}</p>
          <div className="records__badges">
            <StatusBadge
              tone={toneOf<ComplianceCategory>(CATEGORY_TONES, crew.category)}
              label={`${codeText('compliance', crew.category)}${crew.percent === null ? '' : ` · ${percentText(crew.percent)}`}`}
            />
            <StatusBadge tone={toneOf<MedicalStatus>(MEDICAL_STATUS_TONES, crew.medicalStatus)} label={codeText('medicalStatus', crew.medicalStatus)} />
          </div>
        </div>
      </div>
      <dl className="compliance__facts">
        {facts.map(([label, value]) => (
          <div key={label}>
            <dt>{label}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      <h3 className="compliance__subtitle">{ct('crew.required')}</h3>
      {crew.certificates.length === 0 ? <p className="hub__note">{ct('crew.noneRequired')}</p> : null}
      <ul className="compliance__certificates">
        {crew.certificates.map((certificate) => (
          <li key={certificate.typeCode}>
            <span>{certificate.typeName}</span>
            <span className="hub__muted">{certificate.expiresOn ? formatDate(certificate.expiresOn) : none}</span>
            <StatusBadge tone={toneOf<CertificateStatus>(CERTIFICATE_TONES, certificate.status)} label={codeText('certificateStatus', certificate.status)} />
          </li>
        ))}
      </ul>
      {crew.requestOpen ? (
        <p className="hub__muted">{ct('atRisk.open')}</p>
      ) : onRequestRenewal && crew.valid < crew.required ? (
        <button type="button" className="button button--primary print-hidden" onClick={() => onRequestRenewal(crew.crewId)}>
          {ct('atRisk.renew')}
        </button>
      ) : null}
    </>
  )
}
