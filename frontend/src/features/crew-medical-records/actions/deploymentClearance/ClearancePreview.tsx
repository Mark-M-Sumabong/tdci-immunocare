import { Panel } from '../../../../components/Panel.tsx'
import { KeyValueList } from '../../../../components/layout/KeyValueCard.tsx'
import { formatMoment } from '../../../medical-requests/create/format.ts'
import { codeText, rt } from '../../hub/recordsText.ts'
import { clt, dayText } from './clearanceText.ts'
import { watermark, type PreviewContent } from './previewContent.ts'

/** The document's contents, never the document: a draft says so across the page. */
export function ClearancePreview({ content }: { content: PreviewContent }) {
  const { clearance, crew } = content
  const mark = watermark(clearance)
  const approval = clearance?.approval
  return (
    <Panel title={clt('preview.title')} className="clearance__preview print-hidden">
      <div className="clearance__paper">
        {mark ? <p className="clearance__watermark">{mark}</p> : null}
        <p className="hub__muted">{content.company}</p>
        <h3 className="clearance__paper-title">{clt('preview.heading')}</h3>
        <p className="clearance__paper-status">{clt(content.withRestrictions ? 'preview.restricted' : 'preview.cleared')}</p>
        {content.withRestrictions ? <p className="hub__muted">{clt('preview.restrictedNote')}</p> : null}
        <KeyValueList
          emptyValue={rt('none')}
          rows={[
            { id: 'number', label: clt('complete.number'), value: clearance?.number },
            { id: 'name', label: clt('preview.name'), value: crew.name },
            { id: 'id', label: clt('preview.crewId'), value: crew.employeeNumber },
            { id: 'position', label: clt('deployment.position'), value: clearance?.position ?? crew.rank },
            { id: 'type', label: clt('deployment.type'), value: codeText('actions.clearance.types', content.deploymentType) },
            { id: 'vessel', label: clt('deployment.vessel'), value: content.vessel },
            { id: 'join', label: clt('deployment.joinDate'), value: dayText(content.joinDate) },
            { id: 'from', label: clt('details.validFrom'), value: dayText(content.validFrom) },
            { id: 'until', label: clt('details.validUntil'), value: dayText(content.validUntil) },
            { id: 'code', label: clt('complete.code'), value: clearance?.verificationCode },
          ]}
        />
        {/* A name appears only once that person has approved. */}
        <p>
          {approval?.decision === 'approved' && approval.decidedAt
            ? clt('preview.approvedBy', { name: approval.officerName ?? '', title: approval.officerTitle ?? '', date: formatMoment(approval.decidedAt) })
            : clt('preview.notApproved')}
        </p>
      </div>
      <p className="hub__muted">{clt('preview.layout')}</p>
    </Panel>
  )
}
