import { FileSearch, Route, Search, SquareArrowOutUpRight } from 'lucide-react'
import { DataTable, type DataColumn } from '../../../../../components/data/DataTable.tsx'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../../components/feedback/StatusBadge.tsx'
import { InitialsAvatar } from '../../../../../components/layout/EntitySummaryStrip.tsx'
import { KeyValueList } from '../../../../../components/layout/KeyValueCard.tsx'
import { HorizontalWorkflowTracker } from '../../../../../components/navigation/HorizontalWorkflowTracker.tsx'
import { NumberedPager } from '../../../../../components/navigation/NumberedPager.tsx'
import { Panel } from '../../../../../components/Panel.tsx'
import { appPaths } from '../../../../../routes/appRoute.ts'
import { followLink } from '../../../list/followLink.ts'
import { statusTone } from '../../../statusConfig.ts'
import { crewInitials } from '../../hub/hubQuery.ts'
import { appointmentText, ht, hubStatusLabel } from '../../hub/hubText.ts'
import { CrewCell, StatusCell } from '../../hub/requestCells.tsx'
import type { TrackingItem } from '../../types.ts'
import { countedText, ft, matchSteps, stepStateText } from '../flowText.ts'
import type { Asked, SearchOutcome } from './searchQuery.ts'

type SearchResultCardProps = {
  asked: NonNullable<Asked>
  /** The last answer, also while the next one loads. */
  outcome: SearchOutcome | null
  busy: boolean
  error: string | null
  onRetry: () => void
  onPage: (page: number) => void
  onTrackAnother: () => void
}

/** What was found: the one request with its progress, a list to choose from, or the same message for missing and not allowed. */
export function SearchResultCard({ asked, outcome, busy, error, onRetry, onPage, onTrackAnother }: SearchResultCardProps) {
  const title = asked.kind === 'preset' ? ft(`quickTrack.presets.${asked.preset}`) : ft('result.title')
  const summary =
    busy || error || !outcome
      ? null
      : outcome.kind === 'match'
        ? ft('result.found')
        : outcome.kind === 'list'
          ? countedText('result.several', outcome.list.total)
          : ft(asked.kind === 'preset' ? 'result.noPreset' : 'notFound')
  return (
    <Panel
      title={title}
      icon={<FileSearch size={18} aria-hidden="true" />}
      action={summary !== null && outcome?.kind === 'match' ? <StatusBadge label={ft('result.found')} tone="success" /> : undefined}
      className="track__result"
    >
      {/* Read out when the answer arrives; the card shows the same in its own way. */}
      <p className="visually-hidden" role="status">
        {busy ? ft('result.loading') : summary}
      </p>
      <div aria-busy={busy || undefined} className={busy && outcome ? 'track__busy' : undefined}>
        {error ? (
          <InfoCallout tone="danger" title={ft('result.failed')}>
            <p>{error}</p>
            <button type="button" className="button button--small" onClick={onRetry}>
              {ft('result.retry')}
            </button>
          </InfoCallout>
        ) : !outcome ? (
          <p>{ft('result.loading')}</p>
        ) : outcome.kind === 'none' ? (
          <div className="hub__empty">
            <p className="hub__strong">{summary ?? ft('result.loading')}</p>
            {asked.kind === 'search' ? <p>{ft('result.noneHint')}</p> : null}
          </div>
        ) : outcome.kind === 'match' ? (
          <Match {...outcome} onTrackAnother={onTrackAnother} />
        ) : (
          <div className="track__stack">
            <p className="hub__note">{countedText('result.several', outcome.list.total)}</p>
            <DataTable rows={outcome.list.items} columns={COLUMNS()} rowKey={(request) => request.id} caption={ft('result.caption')} busy={busy} />
            <NumberedPager
              page={outcome.list.page}
              pageCount={Math.max(1, Math.ceil(outcome.list.total / outcome.list.pageSize))}
              disabled={busy}
              onPage={onPage}
              texts={{ label: ht('table.pages'), previous: ht('table.previous'), next: ht('table.next'), page: (page) => ht('table.page', { page }) }}
            />
          </div>
        )}
      </div>
    </Panel>
  )
}

function Match({ request, match, onTrackAnother }: Extract<SearchOutcome, { kind: 'match' }> & { onTrackAnother: () => void }) {
  const tracking = appPaths.trackRequest(request.id)
  const details = appPaths.trackRequest(request.id, 'details')
  return (
    <div className="track__stack">
      <div className="track__match">
        <section className="track__crew" aria-label={ft('result.crew')}>
          <InitialsAvatar initials={crewInitials(request.crew.name)} />
          <div className="track__crew-facts">
            <p className="request-detail__crew-name">{request.crew.name}</p>
            <p className="hub__muted">{ft('result.crewId', { code: request.crew.code })}</p>
            <KeyValueList
              rows={[
                { id: 'position', label: ft('result.position'), value: match.position },
                { id: 'vessel', label: ft('result.vessel'), value: match.vesselName ?? ft('result.noVessel') },
                { id: 'department', label: ft('result.department'), value: match.requestingUnit },
              ]}
            />
          </div>
        </section>
        <KeyValueList
          rows={[
            { id: 'request', label: ft('result.request'), value: request.requestNumber },
            { id: 'service', label: ft('result.serviceType'), value: request.serviceType.name },
            { id: 'clinic', label: ft('result.clinic'), value: request.clinic?.name ?? ht('table.noClinic') },
            { id: 'appointment', label: ft('result.appointment'), value: appointmentText(request.clinic) ?? ft('result.none') },
            { id: 'status', label: ft('result.status'), value: <StatusBadge label={hubStatusLabel(request.status)} tone={statusTone(request.status)} /> },
          ]}
        />
      </div>
      <HorizontalWorkflowTracker label={ft('result.progress')} steps={matchSteps(match.steps)} stateText={stepStateText()} />
      <div className="track__buttons">
        <button type="button" className="button" onClick={onTrackAnother}>
          <Search size={16} aria-hidden="true" />
          {ft('trackAnother')}
        </button>
        <a className="button" href={details} onClick={(event) => followLink(event, details)}>
          <SquareArrowOutUpRight size={16} aria-hidden="true" />
          {ft('result.viewDetails')}
        </a>
        <a className="button button--primary" href={tracking} onClick={(event) => followLink(event, tracking)}>
          <Route size={16} aria-hidden="true" />
          {ft('result.viewTracking')}
        </a>
      </div>
    </div>
  )
}

/** The whole row opens step 2, through the number's link. */
const COLUMNS = (): DataColumn<TrackingItem>[] => [
  {
    id: 'request',
    header: ft('result.request'),
    primary: true,
    cell: (request) => {
      const href = appPaths.trackRequest(request.id)
      return (
        <a href={href} aria-label={ft('result.open', { number: request.requestNumber })} onClick={(event) => followLink(event, href)}>
          {request.requestNumber}
        </a>
      )
    },
  },
  { id: 'crew', header: ft('search.crew'), cell: (request) => <CrewCell name={request.crew.name} code={request.crew.code} /> },
  { id: 'service', header: ft('result.serviceType'), cell: (request) => request.serviceType.name },
  { id: 'clinic', header: ft('result.clinic'), cell: (request) => request.clinic?.name ?? <span className="hub__muted">{ht('table.noClinic')}</span> },
  { id: 'appointment', header: ft('result.appointment'), cell: (request) => appointmentText(request.clinic) ?? <span className="hub__muted">{ft('result.none')}</span> },
  { id: 'status', header: ft('result.status'), cell: (request) => <StatusCell request={request} /> },
]
