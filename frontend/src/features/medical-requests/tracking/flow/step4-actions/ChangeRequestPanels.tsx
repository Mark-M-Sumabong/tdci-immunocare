import { useEffect, useId, useRef, type ReactNode } from 'react'
import { InfoCallout } from '../../../../../components/feedback/InfoCallout.tsx'
import { appPaths, navigate } from '../../../../../routes/appRoute.ts'
import { at } from '../../../detail/actions/actionText.ts'
import { CancelFooter } from '../../../detail/actions/cancel/CancelFooter.tsx'
import { CancelForm } from '../../../detail/actions/cancel/CancelForm.tsx'
import { useCancelRequest } from '../../../detail/actions/cancel/useCancelRequest.ts'
import { apiChangeRequestService } from '../../../detail/actions/changeRequestService.ts'
import { RescheduleFooter } from '../../../detail/actions/reschedule/RescheduleFooter.tsx'
import { RescheduleForm } from '../../../detail/actions/reschedule/RescheduleForm.tsx'
import { useReschedule } from '../../../detail/actions/reschedule/useReschedule.ts'
import '../../../detail/actions/actions.css'
import { useUnsavedChanges } from '../../../detail/actions/useUnsavedChanges.tsx'
import { dt } from '../../../detail/detailText.ts'
import type { Loaded } from '../../../detail/useRequestDetail.ts'
import type { RequestDetail } from '../../../types/requestDetail.ts'
import { ft } from '../flowText.ts'

// The Reschedule and Cancel pages' own forms, checks and commands, in step 4's panel (decision 7).

type ChangePanelProps = {
  detail: RequestDetail
  onDone: (what: 'submitted' | 'draft') => void
  onChanged: () => void
  onClose: () => void
}

export function ReschedulePanel({ detail, onDone, onChanged, onClose }: ChangePanelProps) {
  const reschedule = useReschedule({ requestId: detail.id, version: detail.version, enabled: true, service: apiChangeRequestService, onDone, onChanged })
  const unsaved = useUnsavedChanges(reschedule.dirty)
  const canEscalate = detail.allowedActions.includes('escalate')
  return (
    <ChangePanel title={at('pages.reschedule.title')} loaded={reschedule.loaded} footer={<RescheduleFooter reschedule={reschedule} />} onClose={onClose}>
      <RescheduleForm
        detail={detail}
        reschedule={reschedule}
        onEscalate={canEscalate ? () => navigate(appPaths.requestAction(detail.id, 'escalate', 'team')) : undefined}
      />
      {unsaved}
    </ChangePanel>
  )
}

export function CancelPanel({ detail, onDone, onChanged, onClose }: ChangePanelProps) {
  const cancel = useCancelRequest({ requestId: detail.id, version: detail.version, enabled: true, service: apiChangeRequestService, onDone, onChanged })
  const unsaved = useUnsavedChanges(cancel.dirty)
  return (
    <ChangePanel title={at('pages.cancel.title')} loaded={cancel.loaded} footer={<CancelFooter cancel={cancel} />} onClose={onClose}>
      <CancelForm cancel={cancel} />
      {unsaved}
    </ChangePanel>
  )
}

type ChangePanelFrameProps<T> = { title: string; loaded: Loaded<T>; footer: ReactNode; onClose: () => void; children: ReactNode }

function ChangePanel<T>({ title, loaded, footer, onClose, children }: ChangePanelFrameProps<T>) {
  const titleId = useId()
  const heading = useRef<HTMLHeadingElement>(null)
  useEffect(() => heading.current?.focus(), [])
  const { state } = loaded
  return (
    <section className="form-panel" aria-labelledby={titleId}>
      <h2 id={titleId} ref={heading} className="form-panel__title" tabIndex={-1}>
        {title}
      </h2>
      {state.kind === 'loaded' ? (
        <div className="track__change-form">{children}</div>
      ) : state.kind === 'loading' ? (
        <p role="status">{at('loading')}</p>
      ) : (
        <InfoCallout tone="danger">
          <p>{state.kind === 'not-found' ? dt('problems.notFound') : state.kind === 'forbidden' ? dt('problems.forbidden') : at('loadFailed', { message: state.message })}</p>
          {state.kind === 'error' ? (
            <button type="button" className="button button--small" onClick={loaded.retry}>
              {at('retry')}
            </button>
          ) : null}
        </InfoCallout>
      )}
      <div className="form-panel__actions">
        <button type="button" className="button" onClick={onClose}>
          {ft('actions.close')}
        </button>
        {state.kind === 'loaded' ? footer : null}
      </div>
    </section>
  )
}
