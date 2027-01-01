import { ClipboardPlus, Download, FileBadge, FileBarChart, FileHeart, FilePlus2, FileUp, History, Zap } from 'lucide-react'
import type { ReactNode } from 'react'
import { appPaths } from '../../../routes/appRoute.ts'
import { followLink } from '../../medical-requests/list/followLink.ts'
import type { CrewRecordRow } from '../types.ts'
import { LaterButton } from './LaterButton.tsx'
import type { RecordRights } from './recordRights.ts'
import { ht } from './recordsText.ts'

type QuickAccessBarProps = {
  rights: RecordRights
  /** Who the actions are for: the open preview, or the only selected row. The wizard asks when there is nobody. */
  crew: CrewRecordRow | null
  selected: number
  /** How many crew members match; null while unknown. */
  total: number | null
  busy: boolean
  /** Null: the dialog asks who it is for. */
  onUpload: (crewId: number | null) => void
  onRequestUpdate: (crew: CrewRecordRow) => void
  onExport: () => void
  onReport: () => void
  onHistory: () => void
}

export function QuickAccessBar({ rights, crew, selected, total, busy, onUpload, onRequestUpdate, onExport, onReport, onHistory }: QuickAccessBarProps) {
  return (
    <section className="records__actions print-hidden" aria-label={ht('actions.title')}>
      <h2 className="records__actions-title">
        <Zap size={16} aria-hidden="true" />
        {ht('actions.title')}
        {crew ? <span className="hub__muted">{ht('actions.forCrew', { name: crew.name })}</span> : null}
      </h2>
      <div className="records__actions-list">
        {rights.create ? (
          <WizardLink path={appPaths.crewRecordNew({ crewId: crew?.crewId })} icon={<FilePlus2 size={16} aria-hidden="true" />}>
            {ht('actions.create')}
          </WizardLink>
        ) : null}
        {rights.upload ? (
          <button type="button" className="button" onClick={() => onUpload(crew?.crewId ?? null)}>
            <FileUp size={16} aria-hidden="true" />
            {ht('actions.upload')}
          </button>
        ) : null}
        {rights.requestUpdate ? (
          // A record update can answer the open request, so it doesn't stop one.
          crew && (rights.startUpdate || !crew.updateRequested) ? (
            <button type="button" className="button" onClick={() => onRequestUpdate(crew)}>
              <ClipboardPlus size={16} aria-hidden="true" />
              {ht('actions.requestUpdate')}
            </button>
          ) : (
            <LaterButton why={ht(crew ? 'actions.alreadyRequested' : 'actions.chooseCrew')}>
              <ClipboardPlus size={16} aria-hidden="true" />
              {ht('actions.requestUpdate')}
            </LaterButton>
          )
        ) : null}
        {rights.summary ? (
          crew ? (
            <WizardLink path={appPaths.crewSummaryNew(crew.crewId)} icon={<FileHeart size={16} aria-hidden="true" />}>
              {ht('actions.summary')}
            </WizardLink>
          ) : (
            <LaterButton why={ht('actions.chooseCrew')}>
              <FileHeart size={16} aria-hidden="true" />
              {ht('actions.summary')}
            </LaterButton>
          )
        ) : null}
        {rights.createClearance ? (
          crew ? (
            <WizardLink path={appPaths.crewClearanceNew(crew.crewId)} icon={<FileBadge size={16} aria-hidden="true" />}>
              {ht('actions.clearance')}
            </WizardLink>
          ) : (
            <LaterButton why={ht('actions.chooseCrew')}>
              <FileBadge size={16} aria-hidden="true" />
              {ht('actions.clearance')}
            </LaterButton>
          )
        ) : null}
        {rights.export ? (
          <button type="button" className="button" disabled={busy || (selected === 0 && total === 0)} onClick={onExport}>
            <Download size={16} aria-hidden="true" />
            {selected > 0 ? ht('actions.exportSelected', { count: selected }) : ht('actions.export')}
          </button>
        ) : null}
        {rights.viewCompliance ? (
          <WizardLink path={appPaths.crewCompliance} icon={<FileBarChart size={16} aria-hidden="true" />}>
            {ht('actions.report')}
          </WizardLink>
        ) : rights.export ? (
          // Without the report page, the figures as a file, as before (C-16).
          <button type="button" className="button" disabled={busy} onClick={onReport}>
            <FileBarChart size={16} aria-hidden="true" />
            {ht('actions.report')}
          </button>
        ) : null}
        <button type="button" className="button" onClick={onHistory}>
          <History size={16} aria-hidden="true" />
          {ht('actions.history')}
        </button>
      </div>
    </section>
  )
}

function WizardLink({ path, icon, children }: { path: string; icon: ReactNode; children: ReactNode }) {
  return (
    <a className="button" href={path} onClick={(event) => followLink(event, path)}>
      {icon}
      {children}
    </a>
  )
}
