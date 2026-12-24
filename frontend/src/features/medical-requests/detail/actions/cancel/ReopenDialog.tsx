import { ReasonDialog } from '../../ReasonDialog.tsx'
import { classifyActionProblem } from '../actionProblems.ts'
import { at } from '../actionText.ts'
import { apiChangeRequestService, type ChangeRequestService } from '../changeRequestService.ts'
import type { ChangeRequestChange } from '../types.ts'
import { useChangeReasons } from '../useChangeRequest.ts'

type ReopenDialogProps = {
  requestId: number
  requestNumber: string
  /** The request's version; updated when the page reloads after a conflict. */
  version: number
  /** Defaults to the real API. */
  service?: ChangeRequestService
  onClose: () => void
  onDone: () => void
  onChanged: () => void
}

/** Asks to reopen a cancelled request (medical-request-actions.md, Part 2, decision 16): a reason, and a note with some. */
export function ReopenDialog({ requestId, requestNumber, version, service = apiChangeRequestService, onClose, onDone, onChanged }: ReopenDialogProps) {
  const reasons = useChangeReasons('reopen', true, service)
  const { state } = reasons
  return (
    <ReasonDialog<ChangeRequestChange>
      title={at('reopen.title', { number: requestNumber })}
      description={
        <>
          <p>{at('reopen.text')}</p>
          {state.kind !== 'loaded' && state.kind !== 'loading' ? (
            <div role="alert">
              <p>{at('reopen.reasonsFailed', { message: state.kind === 'error' ? state.message : at('problems.forbidden') })}</p>
              <button type="button" className="button button--small" onClick={reasons.retry}>
                {at('retry')}
              </button>
            </div>
          ) : null}
        </>
      }
      submitLabel={at('reopen.submit')}
      busyLabel={at('reopen.busy')}
      choice={{
        kind: 'select',
        label: at('reopen.reason'),
        field: 'reasonCode',
        placeholder: at(state.kind === 'loading' ? 'reopen.reasonsLoading' : 'reopen.reasonPlaceholder'),
        options: state.kind === 'loaded' ? state.value.map((reason) => ({ value: reason.code, label: reason.name, requiresText: reason.requiresNote })) : [],
      }}
      text={{ label: at('reopen.note'), field: 'reasonText', missing: at('reopen.noteRequired') }}
      submit={({ choice, text }, key) => service.reopen(requestId, { reasonCode: choice, reasonText: text, version }, key)}
      classify={classifyActionProblem}
      onClose={onClose}
      onDone={onDone}
      onChanged={onChanged}
    />
  )
}
