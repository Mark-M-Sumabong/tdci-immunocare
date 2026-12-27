import { ArrowLeft } from 'lucide-react'
import { useEffect, useState } from 'react'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { SuccessBanner } from '../../../../../components/feedback/SuccessBanner.tsx'
import { appPaths, navigate } from '../../../../../routes/appRoute.ts'
import { formatMoment } from '../../../create/format.ts'
import { useKept } from '../../hub/useKept.ts'
import type { TrackingServices } from '../../services/index.ts'
import type { RequestTracking } from '../../types.ts'
import { ft } from '../flowText.ts'
import { ActionHistoryCard } from './ActionHistoryCard.tsx'
import { ActionPanel, NotAvailable } from './ActionPanel.tsx'
import { AvailableActionsList } from './AvailableActionsList.tsx'
import { RecommendedActionsCard } from './RecommendedActionsCard.tsx'
import { actionDoneText, actionPagePath, type ActionDone } from './relatedActions.ts'

type RelatedActionsPageProps = {
  view: RequestTracking
  /** The action in the address, as written. */
  part: string | null
  services: TrackingServices
  /** Changes when the request is loaded again: the actions load again too. */
  round: number
  onChanged: () => void
}

/**
 * Step 4, Related Actions (medical-request-tracking.md, Module D2): what the viewer can do now, the chosen action's form,
 * the latest activity and what to do next. The server decides what is offered, and checks it again on every command.
 */
export function RelatedActionsPage({ view, part, services, round, onChanged }: RelatedActionsPageProps) {
  const { id } = view.frame
  const { value: related, busy, error, retry } = useKept(`${id}-${round}`, (signal) => services.actions.get(id, signal))
  const [done, setDone] = useState<{ what: ActionDone; at: number } | null>(null)
  // The form is finished or closed; its address follows once it is off the screen, so it has nothing left to ask about.
  const [closing, setClosing] = useState(false)
  // A form that was opened stays, with what was entered and why it was refused, also when a reload no longer offers it.
  const [opened, setOpened] = useState(false)
  const [lastPart, setLastPart] = useState(part)
  if (part !== lastPart) {
    setLastPart(part)
    setClosing(false)
    setOpened(false)
    if (part !== null) {
      setDone(null)
    }
  }

  const code = closing ? null : part
  const action = related?.actions.find((offered) => offered.code === code) ?? null
  const page = action ? actionPagePath(id, action) : null
  const offered = action !== null && action.available && page === null
  if (offered && !opened) {
    setOpened(true)
  }

  useEffect(() => {
    if (closing) {
      navigate(appPaths.trackRequest(id, 'actions'), { replace: true })
    }
  }, [closing, id])
  // Edit, Escalate and Reopen have a page of their own; Back from it skips this address.
  useEffect(() => {
    if (page) {
      navigate(page, { replace: true })
    }
  }, [page])

  const finish = (what: ActionDone, stay = false) => {
    setDone({ what, at: Date.now() })
    setClosing(!stay)
    onChanged()
  }

  if (error) {
    return (
      <InfoCallout tone="danger">
        <p>{ft('actions.loadFailed', { message: error })}</p>
        <button type="button" className="button button--small" onClick={retry}>
          {ft('view.retry')}
        </button>
      </InfoCallout>
    )
  }
  if (!related) {
    return <p role="status">{ft('actions.loading')}</p>
  }
  const doneText = done ? actionDoneText(done.what) : null

  return (
    <div className="track__view" aria-busy={busy || undefined}>
      {done && doneText ? (
        <div className="print-hidden" key={done.at}>
          <SuccessBanner title={doneText.title} message={doneText.message}>
            {'looksClinical' in done.what && done.what.looksClinical ? <p className="success-banner__message">{ft('actions.done.looksClinical')}</p> : null}
          </SuccessBanner>
        </div>
      ) : null}
      <div className="track__actions">
        <AvailableActionsList id={id} related={related} current={code} />
        <div className="track__panel">
          {code === null ? (
            <InfoCallout title={ft('actions.choose')}>
              <p>{ft(related.actions.length === 0 ? 'view.noActions' : 'actions.chooseText')}</p>
            </InfoCallout>
          ) : page ? (
            <p role="status">{ft('actions.opening')}</p>
          ) : offered || opened ? (
            <ActionPanel
              key={code}
              code={code}
              view={view}
              reminder={related.reminder}
              services={services}
              onClose={() => setClosing(true)}
              onDone={finish}
              onChanged={onChanged}
            />
          ) : action && related.reminder?.nextAt ? (
            <InfoCallout title={ft('actions.reminder.waiting')}>
              <p>{ft('actions.reminder.next', { time: formatMoment(related.reminder.nextAt) })}</p>
            </InfoCallout>
          ) : (
            <NotAvailable />
          )}
        </div>
      </div>
      <div className="track__lower">
        <ActionHistoryCard activity={related.history} frame={view.frame} />
        <RecommendedActionsCard id={id} items={related.recommendations} />
      </div>
      <footer className="request-detail__footer print-hidden">
        <button type="button" className="button" onClick={() => navigate(appPaths.trackRequest(id, 'details'))}>
          <ArrowLeft size={16} aria-hidden="true" />
          {ft('steps.details')}
        </button>
        <p className="hub__muted hub__note">{ft('actions.footer')}</p>
      </footer>
    </div>
  )
}
