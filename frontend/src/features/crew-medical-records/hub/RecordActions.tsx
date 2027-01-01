import { appPaths } from '../../../routes/appRoute.ts'
import { followLink } from '../../medical-requests/list/followLink.ts'
import type { CrewRecordRow } from '../types.ts'
import { LaterButton } from './LaterButton.tsx'
import type { RecordRights } from './recordRights.ts'
import { ht } from './recordsText.ts'

type RecordActionsProps = {
  crewId: number
  /** Null while the record loads. */
  crew: CrewRecordRow | null
  rights: RecordRights
  onRequestUpdate: (crew: CrewRecordRow) => void
  onRequestRenewal: (crewId: number) => void
}

/** What can be done with one record: the same in the preview and on the full record. */
export function RecordActions({ crewId, crew, rights, onRequestUpdate, onRequestRenewal }: RecordActionsProps) {
  // Who may not prepare record updates keeps the wizard's update mode.
  const updatePath = rights.startUpdate ? appPaths.crewRecordUpdateNew({ crewId }) : appPaths.crewRecordNew({ mode: 'update', crewId })
  return (
    <>
      {(rights.startUpdate || rights.create) && crew ? (
        crew.medicalStatus === 'no-record' && !rights.startUpdate ? (
          <LaterButton why={ht('actions.noRecord')}>{ht('preview.updateRecord')}</LaterButton>
        ) : (
          <a className="button" href={updatePath} onClick={(event) => followLink(event, updatePath)}>
            {ht('preview.updateRecord')}
          </a>
        )
      ) : null}
      {rights.createRequest ? (
        <button type="button" className="button" onClick={() => onRequestRenewal(crewId)}>
          {ht('preview.requestRenewal')}
        </button>
      ) : null}
      {crew && ((rights.requestUpdate && !rights.startUpdate) || rights.summary || rights.createClearance) ? (
        <details className="records__more">
          <summary className="button">{ht('preview.more')}</summary>
          <div className="records__more-list">
            {/* Update Record opens the same page for those who prepare updates. */}
            {rights.requestUpdate && !rights.startUpdate ? (
              crew.updateRequested ? (
                <LaterButton why={ht('actions.alreadyRequested')}>{ht('actions.requestUpdate')}</LaterButton>
              ) : (
                <button type="button" className="button" onClick={() => onRequestUpdate(crew)}>
                  {ht('actions.requestUpdate')}
                </button>
              )
            ) : null}
            {rights.summary ? (
              <a className="button" href={appPaths.crewSummaryNew(crewId)} onClick={(event) => followLink(event, appPaths.crewSummaryNew(crewId))}>
                {ht('actions.summary')}
              </a>
            ) : null}
            {rights.createClearance ? (
              <a className="button" href={appPaths.crewClearanceNew(crewId)} onClick={(event) => followLink(event, appPaths.crewClearanceNew(crewId))}>
                {ht('actions.clearance')}
              </a>
            ) : null}
          </div>
        </details>
      ) : null}
    </>
  )
}
