import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { EntitySummaryStrip, InitialsAvatar } from '../../../components/layout/EntitySummaryStrip.tsx'
import { formatDate } from '../../../utils/format.ts'
import { crewInitials } from '../../medical-requests/tracking/hub/hubQuery.ts'
import { codeText, COMPLIANCE_TONES, ht, MEDICAL_STATUS_TONES, rt, vesselText } from '../hub/recordsText.ts'
import type { CrewRecordRow } from '../types.ts'

/** Who it is and where the record stands. Status level only: everyone who opens the record may read it. */
export function CrewRecordSummary({ crew }: { crew: CrewRecordRow }) {
  return (
    <EntitySummaryStrip
      label={rt('record.summary')}
      lead={
        <div className="crew-record__who">
          <InitialsAvatar initials={crewInitials(crew.name)} />
          <div className="hub__stack">
            <span className="hub__strong">{crew.name}</span>
            <span className="hub__muted">{ht('preview.crewId', { id: crew.employeeNumber })}</span>
          </div>
        </div>
      }
      items={[
        { id: 'rank', label: rt('record.rank'), value: crew.rank },
        { id: 'assignment', label: rt('record.assignment'), value: vesselText(crew.vessel) },
        {
          id: 'status',
          label: rt('record.medicalStatus'),
          value: <StatusBadge label={codeText('medicalStatus', crew.medicalStatus)} tone={MEDICAL_STATUS_TONES[crew.medicalStatus] ?? 'neutral'} />,
        },
        {
          id: 'compliance',
          label: rt('record.compliance'),
          value: <StatusBadge label={codeText('compliance', crew.compliance)} tone={COMPLIANCE_TONES[crew.compliance] ?? 'neutral'} />,
        },
        { id: 'expiry', label: rt('record.nextExpiry'), value: crew.nextExpiry ? formatDate(crew.nextExpiry) : rt('record.noExpiry') },
      ]}
    />
  )
}
