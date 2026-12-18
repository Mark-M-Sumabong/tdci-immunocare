import { useEffect, useState } from 'react'
import { describeProblem } from '../services/http.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type { DocumentRequirement, RejectionReason, ReviewDone } from '../types/requestDetail.ts'
import { conditionText, docText } from './documentReviewText.ts'
import { ReasonDialog } from './ReasonDialog.tsx'

/** The document a review dialog acts on: its name for the title and its concurrency token. */
export type ReviewTarget = { id: number; fileName: string; documentType: string; version: number }

type CommonProps = {
  requestId: number
  service: RequestDetailService
  onClose: () => void
  onDone: (result: ReviewDone) => void
  /** The tab reloads (a conflict, or the document is gone); the dialog stays open with its message. */
  onChanged: () => void
}

/** Verify (section 14.3): an optional note, then the document counts toward approval (D4). */
export function VerifyDocumentDialog({ requestId, document, service, onClose, onDone, onChanged }: CommonProps & { document: ReviewTarget }) {
  const text = (key: string) => docText(`verifyDialog.${key}`, { name: document.fileName, type: document.documentType })
  return (
    <ReasonDialog
      title={text('title')}
      description={<p>{text('description')}</p>}
      submitLabel={text('submit')}
      busyLabel={text('busy')}
      text={{ label: text('note'), field: 'note' }}
      submit={({ text: note }, key) => service.verifyDocument(requestId, document.id, { version: document.version, note }, key)}
      onClose={onClose}
      onDone={onDone}
      onChanged={onChanged}
    />
  )
}

type ReasonsState = { kind: 'loading' } | { kind: 'loaded'; value: RejectionReason[] } | { kind: 'error'; message: string }

/** Reject: a reason from the client's list (its text required when the reason asks for one, e.g. Other). */
export function RejectDocumentDialog({ requestId, document, service, onClose, onDone, onChanged }: CommonProps & { document: ReviewTarget }) {
  const text = (key: string, options?: Record<string, unknown>) =>
    docText(`rejectDialog.${key}`, { name: document.fileName, type: document.documentType, ...options })
  const [reasons, setReasons] = useState<ReasonsState>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const controller = new AbortController()
    service.rejectionReasons(controller.signal).then(
      (value) => setReasons({ kind: 'loaded', value }),
      (problem: unknown) => {
        if (!controller.signal.aborted) {
          setReasons({ kind: 'error', message: describeProblem(problem) })
        }
      },
    )
    return () => controller.abort()
  }, [service, attempt])

  const options = reasons.kind === 'loaded' ? reasons.value.map((reason) => ({ value: reason.code, label: reason.name, requiresText: reason.requiresText })) : []
  return (
    <ReasonDialog
      title={text('title')}
      description={
        <>
          <p>{text('description')}</p>
          {reasons.kind === 'error' ? (
            <p className="request-overview__error" role="alert">
              {text('reasonsFailed', { message: reasons.message })}{' '}
              <button
                type="button"
                className="button button--small"
                onClick={() => {
                  setReasons({ kind: 'loading' })
                  setAttempt((n) => n + 1)
                }}
              >
                {text('retry')}
              </button>
            </p>
          ) : null}
        </>
      }
      submitLabel={text('submit')}
      busyLabel={text('busy')}
      tone="danger"
      choice={{
        kind: 'select',
        label: text('reason'),
        field: 'reasonCode',
        options,
        placeholder: reasons.kind === 'loading' ? text('reasonsLoading') : text('reasonPlaceholder'),
      }}
      text={{ label: text('text'), field: 'text' }}
      submit={({ choice, text: details }, key) =>
        service.rejectDocument(requestId, document.id, { version: document.version, reasonCode: choice ?? '', text: details }, key)
      }
      onClose={onClose}
      onDone={onDone}
      onChanged={onChanged}
    />
  )
}

/** Set Applicability: whether a Conditional requirement applies to this request, with a reason (D1). */
export function ApplicabilityDialog({
  requestId,
  requirement,
  service,
  onClose,
  onDone,
  onChanged,
}: CommonProps & { requirement: DocumentRequirement }) {
  const text = (key: string) =>
    docText(`applicabilityDialog.${key}`, { name: requirement.documentType, condition: conditionText(requirement.conditionNote) })
  return (
    <ReasonDialog
      title={text('title')}
      description={<p>{text('description')}</p>}
      submitLabel={text('submit')}
      busyLabel={text('busy')}
      choice={{
        kind: 'pills',
        label: text('choice'),
        field: 'applies',
        options: [
          { value: 'true', label: text('applies') },
          { value: 'false', label: text('doesNotApply') },
        ],
      }}
      text={{ label: text('reason'), field: 'reason', required: true }}
      submit={({ choice, text: reason }, key) =>
        service.setRequirementApplicability(requestId, requirement.id, { version: requirement.version, applies: choice === 'true', reason: reason ?? '' }, key)
      }
      onClose={onClose}
      onDone={onDone}
      onChanged={onChanged}
    />
  )
}
