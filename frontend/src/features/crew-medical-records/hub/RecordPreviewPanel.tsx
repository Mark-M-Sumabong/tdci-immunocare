import { ExternalLink } from 'lucide-react'
import { useState } from 'react'
import { DetailPanel } from '../../../components/DetailPanel.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { InitialsAvatar } from '../../../components/layout/EntitySummaryStrip.tsx'
import { FilterTabs } from '../../../components/navigation/FilterTabs.tsx'
import { appPaths } from '../../../routes/appRoute.ts'
import { followLink } from '../../medical-requests/list/followLink.ts'
import { crewInitials } from '../../medical-requests/tracking/hub/hubQuery.ts'
import { useKept } from '../../medical-requests/tracking/hub/useKept.ts'
import type { RecordPreviewService } from '../services/recordPreview.ts'
import { PREVIEW_TABS, type CrewRecordRow, type RecordPreview, type RecordPreviewTab } from '../types.ts'
import type { CloseUpdate } from './CloseUpdateDialog.tsx'
import { RecordActions } from './RecordActions.tsx'
import { RecordNotices } from './RecordNotices.tsx'
import { RecordSection } from './RecordPreviewSections.tsx'
import type { RecordRights } from './recordRights.ts'
import { codeText, COMPLIANCE_TONES, ht, MEDICAL_STATUS_TONES, rt, vesselText } from './recordsText.ts'
import { useRecordFileViewer } from './useRecordFileViewer.tsx'

type RecordPreviewPanelProps = {
  crewId: number
  /** The table's row, shown while the preview loads; null when the crew member isn't on the page. */
  row: CrewRecordRow | null
  rights: RecordRights
  service: RecordPreviewService
  /** Goes up when the record changed, to load it again. */
  version: number
  onClose: () => void
  onRequestUpdate: (crew: CrewRecordRow) => void
  onRequestRenewal: (crewId: number) => void
  onCloseUpdate: (close: CloseUpdate) => void
  onSetReview: (crew: CrewRecordRow, review: RecordPreview['nextReview']) => void
}

/** The side preview (section 4), beside the table on wide screens and a drawer on small ones. */
export function RecordPreviewPanel(props: RecordPreviewPanelProps) {
  const [tab, setTab] = useState<RecordPreviewTab>('certificates')
  // Another crew member starts empty: one person's record never stands under another's name.
  return <Preview key={props.crewId} {...props} tab={tab} onTab={setTab} />
}

function Preview({ crewId, row, rights, service, version, onClose, onRequestUpdate, onRequestRenewal, onCloseUpdate, onSetReview, tab, onTab }: RecordPreviewPanelProps & { tab: RecordPreviewTab; onTab: (tab: RecordPreviewTab) => void }) {
  const { value, busy, error, retry } = useKept(`${tab}-${version}`, (signal) => service.get(crewId, tab, signal))
  const files = useRecordFileViewer(crewId, service)
  const crew = value?.crew ?? row
  return (
    <DetailPanel
      title={crew?.name ?? ht('preview.title')}
      onClose={onClose}
      closeLabel={ht('preview.close')}
      className="hub__preview print-hidden"
      actions={
        <>
          <a className="button button--primary" href={appPaths.crewRecord(crewId)} onClick={(event) => followLink(event, appPaths.crewRecord(crewId))}>
            <ExternalLink size={16} aria-hidden="true" />
            {ht('preview.openFull')}
          </a>
          <RecordActions crewId={crewId} crew={crew} rights={rights} onRequestUpdate={onRequestUpdate} onRequestRenewal={onRequestRenewal} />
        </>
      }
    >
      {crew ? (
        <section className="hub__preview-crew">
          <InitialsAvatar initials={crewInitials(crew.name)} size={44} />
          <div className="hub__stack">
            <span className="hub__muted">{ht('preview.crewId', { id: crew.employeeNumber })}</span>
            <span>{crew.rank}</span>
            <span className="hub__muted">{vesselText(crew.vessel)}</span>
            <span className="records__badges">
              <StatusBadge
                label={codeText('medicalStatus', crew.medicalStatus)}
                tone={MEDICAL_STATUS_TONES[crew.medicalStatus] ?? 'neutral'}
                prefix={ht('preview.statusPrefix')}
              />
              <StatusBadge label={codeText('compliance', crew.compliance)} tone={COMPLIANCE_TONES[crew.compliance] ?? 'neutral'} prefix={ht('preview.compliancePrefix')} />
            </span>
          </div>
        </section>
      ) : null}
      <RecordNotices crew={crew} value={value} rights={rights} onCloseUpdate={onCloseUpdate} onSetReview={onSetReview} />
      <FilterTabs
        className="hub__preview-tabs"
        label={ht('preview.tabsLabel')}
        activeId={tab}
        tabs={PREVIEW_TABS.map((id) => ({ id, label: ht(`preview.tabs.${id}`) }))}
        onChange={onTab}
      />
      <div className="hub__preview-sections" aria-busy={busy}>
        {error ? (
          <InfoCallout tone="danger">
            <p>{ht('preview.loadFailed', { message: error })}</p>
            <button type="button" className="button button--small" onClick={retry}>
              {rt('retry')}
            </button>
          </InfoCallout>
        ) : busy || !value ? (
          <p role="status">{ht('preview.loading')}</p>
        ) : (
          <RecordSection preview={value} requestLinks={rights.viewRequests} onView={files.view} />
        )}
        {files.error ? (
          <p className="hub__problem" role="alert">
            {files.error}
          </p>
        ) : null}
      </div>
      {files.dialog}
    </DetailPanel>
  )
}
