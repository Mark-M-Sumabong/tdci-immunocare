import { RefreshCw, Search } from 'lucide-react'
import { useEffect, useState } from 'react'
import { CopyableValue } from '../../../../components/feedback/CopyableValue.tsx'
import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../../components/feedback/StatusBadge.tsx'
import { navigate, type TrackStep } from '../../../../routes/appRoute.ts'
import { listAddress } from '../../../../routes/listReturn.ts'
import { dt } from '../../detail/detailText.ts'
import { ApiProblem } from '../../services/http.ts'
import { statusTone } from '../../statusConfig.ts'
import { hubStatusLabel } from '../hub/hubText.ts'
import { useKept } from '../hub/useKept.ts'
import type { TrackingServices } from '../services/index.ts'
import { ft } from './flowText.ts'
import { rememberTracked } from './lastTracked.ts'
import { ViewTrackingStep } from './step2-tracking/ViewTrackingStep.tsx'
import { FullDetailsPage } from './step3-details/FullDetailsPage.tsx'
import { RelatedActionsPage } from './step4-actions/RelatedActionsPage.tsx'
import { TrackFlowLayout } from './TrackFlowLayout.tsx'

type TrackedRequestProps = {
  id: number
  step: TrackStep
  /** The tab or the action in the address, as written. */
  part: string | null
  services: TrackingServices
}

/** Steps 2 to 4 of one request. A request the user can't open reads as one that doesn't exist. */
export function TrackedRequest({ id, step, part, services }: TrackedRequestProps) {
  // Raised by Refresh and after every action, so steps 2 to 4 all load again.
  const [round, setRound] = useState(0)
  const reload = () => setRound((count) => count + 1)
  const { value, busy, error } = useKept(`${id}-${round}`, async (signal) => {
    try {
      return { view: await services.tracking.get(id, signal) }
    } catch (problem) {
      if (problem instanceof ApiProblem && problem.kind === 'not-found') {
        return { view: null }
      }
      throw problem
    }
  })
  const view = value?.view ?? null
  const missing = value !== null && view === null

  // Step 1's stepper leads back to a request that opened, never to one that wasn't found.
  useEffect(() => {
    if (value) {
      rememberTracked(value.view ? id : null)
    }
  }, [value, id])

  const trackAnother = (
    <button type="button" className="button" onClick={() => navigate(listAddress('track'))}>
      <Search size={16} aria-hidden="true" />
      {ft('trackAnother')}
    </button>
  )
  return (
    <TrackFlowLayout
      step={step}
      requestId={missing ? null : id}
      subtitle={ft(step === 'tracking' ? 'view.subtitle' : `${step}.subtitle`)}
      meta={
        view ? (
          <>
            <CopyableValue
              value={view.frame.requestNumber}
              copyLabel={dt('copy', { number: view.frame.requestNumber })}
              copiedLabel={dt('copied')}
              failedLabel={dt('copyFailed')}
            />
            <StatusBadge label={hubStatusLabel(view.frame.status)} tone={statusTone(view.frame.status)} prefix={ft('view.statusPrefix')} />
          </>
        ) : undefined
      }
      actions={
        <>
          {view ? (
            <button type="button" className="button" disabled={busy} onClick={reload}>
              <RefreshCw size={16} aria-hidden="true" />
              {busy ? ft('view.refreshing') : ft('view.refresh')}
            </button>
          ) : null}
          {trackAnother}
        </>
      }
    >
      {error ? (
        <InfoCallout tone="danger">
          <p>{ft('view.loadFailed', { message: error })}</p>
          <button type="button" className="button button--small" onClick={reload}>
            {ft('view.retry')}
          </button>
        </InfoCallout>
      ) : missing ? (
        <div className="hub__empty" role="status">
          <p className="hub__strong">{ft('notFound')}</p>
        </div>
      ) : !view ? (
        <p role="status">{ft('view.loading')}</p>
      ) : step === 'tracking' ? (
        <ViewTrackingStep view={view} busy={busy} />
      ) : step === 'details' ? (
        <FullDetailsPage detail={view.frame} part={part} service={services.tabs} round={round} onChanged={reload} />
      ) : (
        <RelatedActionsPage view={view} part={part} services={services} round={round} onChanged={reload} />
      )}
    </TrackFlowLayout>
  )
}
