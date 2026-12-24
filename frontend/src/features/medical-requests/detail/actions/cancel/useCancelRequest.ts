import { useRef, useState } from 'react'
import { useRefreshOnReturn } from '../../../../../hooks/useRefreshOnReturn.ts'
import { useLoad } from '../../useRequestDetail.ts'
import { classifyActionProblem } from '../actionProblems.ts'
import { at } from '../actionText.ts'
import type { ChangeRequestService } from '../changeRequestService.ts'
import { keepLast } from '../reschedule/rescheduleForm.ts'
import type { ChangeReason, ChangeRequest, CancellationPreview } from '../types.ts'
import { initialForm, payloadOf, sameForm, validateForm, type CancellationErrors, type CancellationFormState } from './cancellationForm.ts'

export type CancelSource = { preview: CancellationPreview; reasons: ChangeReason[]; draft: ChangeRequest | null }

/** One attempt at sending: the same content keeps its key, so a retry after no answer never asks twice. */
type Attempt = { body: string; key: string; draftVersion?: number }

type Busy = 'draft' | 'check' | 'submit'

const ERROR_FIELDS = ['reasonCode', 'effectiveDate', 'reasonText', 'chargesAcknowledged']

type Options = {
  requestId: number
  /** The request's version on screen; null while it loads. */
  version: number | null
  enabled: boolean
  service: ChangeRequestService
  /** A finished step: the cancellation waits for approval, or is kept as a draft. */
  onDone: (what: 'submitted' | 'draft') => void
  /** The request or the cancellation moved on: the page loads again, keeping what the viewer entered. */
  onChanged: () => void
}

/** The Cancel page's form: the impact and the approvers now, Save as Draft and Submit. */
export function useCancelRequest({ requestId, version, enabled, service, onDone, onChanged }: Options) {
  const lastLoadedAt = useRef(0)
  const load = useRef(keepLast<CancelSource>())
  const loaded = useLoad<CancelSource>(`cancel-form:${requestId}`, enabled, (signal) =>
    load.current(String(requestId), async () => {
      const [preview, reasons, drafts] = await Promise.all([
        service.previewCancellation(requestId, signal),
        service.reasons('cancellation', signal),
        service.list(requestId, 'Cancellation', signal),
      ])
      const draft = drafts.items.find((item) => item.status === 'Draft')
      lastLoadedAt.current = Date.now()
      return { preview, reasons: reasons.items, draft: draft ? await service.get(draft.id, signal) : null }
    }),
  )
  // The dates and the impact depend on today and on the examination, so they move while the page is left open.
  useRefreshOnReturn(enabled, loaded.refresh, lastLoadedAt)
  const source = loaded.state.kind === 'loaded' ? loaded.state.value : null

  // What the viewer entered; null until then. After saving, the server's draft takes its place.
  const [entered, setEntered] = useState<{ form: CancellationFormState; savedFrom?: CancelSource } | null>(null)
  const [errors, setErrors] = useState<CancellationErrors>({})
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState<Busy | null>(null)
  const [confirming, setConfirming] = useState<CancellationPreview | null>(null)
  const running = useRef(false)
  const attempt = useRef<Attempt | null>(null)

  const initial = source ? initialForm(source.draft, source.preview) : null
  const saved = entered?.savedFrom !== undefined
  const current = entered && (!saved || entered.savedFrom === source) ? entered.form : initial
  const dirty = enabled && !saved && current !== null && initial !== null && !sameForm(current, initial)

  const change = (values: Partial<CancellationFormState>) => {
    if (!current) {
      return
    }
    setEntered({ form: { ...current, ...values } })
    setErrors((present) => Object.fromEntries(Object.entries(present).filter(([field]) => !(field in values))))
    setError(null)
  }

  /** Runs one command at a time and shows its refusal; true when it went through. */
  const run = async (kind: Busy, command: () => Promise<void>): Promise<boolean> => {
    if (running.current) {
      return false
    }
    running.current = true
    setBusy(kind)
    setError(null)
    try {
      await command()
      return true
    } catch (problem: unknown) {
      const outcome = classifyActionProblem(problem, ERROR_FIELDS)
      setErrors(outcome.fieldErrors)
      setError(outcome.message ?? (Object.keys(outcome.fieldErrors).length > 0 ? at('edit.checkFields') : null))
      if (outcome.changed) {
        loaded.refresh()
        onChanged()
      }
      // After no answer the confirmation stays, to try the same attempt again.
      if (!outcome.keepKey) {
        attempt.current = null
        setConfirming(null)
      }
      return false
    } finally {
      running.current = false
      setBusy(null)
    }
  }

  const reasonInput = (form: CancellationFormState) => ({ reasonCode: form.reasonCode || null, reasonText: form.reasonText.trim() || null })

  const finish = (form: CancellationFormState, from: CancelSource, what: 'submitted' | 'draft') => {
    setConfirming(null)
    setEntered({ form, savedFrom: from })
    attempt.current = null
    loaded.refresh()
    onDone(what)
  }

  const saveDraft = async () => {
    if (!source || !current) {
      return
    }
    const payload = payloadOf(current)
    const done = await run('draft', async () => {
      if (source.draft) {
        await service.updateDraft(source.draft.id, { version: source.draft.version, payload, ...reasonInput(current) })
      } else {
        await service.create(requestId, { kind: 'Cancellation', payload, ...reasonInput(current), submit: false, requestVersion: null }, crypto.randomUUID())
      }
    })
    if (done) {
      finish(current, source, 'draft')
    }
  }

  /** Submit: checks once more, then asks before anyone is told. */
  const review = async () => {
    if (!source || !current) {
      return
    }
    const problems = validateForm(current, source.preview, source.reasons)
    setErrors(problems)
    if (Object.keys(problems).length > 0) {
      setError(at('edit.checkFields'))
      return
    }
    await run('check', async () => {
      const preview = await service.previewCancellation(requestId)
      const now = validateForm(current, preview, source.reasons)
      if (preview.changePending) {
        setError(at('edit.changePending'))
        onChanged()
      } else if (preview.version !== version) {
        // Changed since the page loaded: show the request as it is now first.
        setError(at('problems.changed'))
        loaded.refresh()
        onChanged()
      } else if (Object.keys(now).length > 0) {
        setErrors(now)
        setError(at('edit.checkFields'))
        loaded.refresh()
      } else {
        setConfirming(preview)
      }
    })
  }

  const submit = async () => {
    if (!source || !current || !confirming) {
      return
    }
    const payload = payloadOf(current)
    const reason = reasonInput(current)
    const requestVersion = confirming.version
    const body = JSON.stringify([payload, reason, requestVersion])
    const present = attempt.current?.body === body ? attempt.current : { body, key: crypto.randomUUID() }
    attempt.current = present
    const done = await run('submit', async () => {
      if (source.draft) {
        // The draft first takes what is on screen, unless the last attempt already saved it and got no answer after.
        const draftVersion = present.draftVersion ?? (await service.updateDraft(source.draft.id, { version: source.draft.version, payload, ...reason })).version
        present.draftVersion = draftVersion
        await service.submit(source.draft.id, { version: draftVersion, requestVersion }, present.key)
      } else {
        await service.create(requestId, { kind: 'Cancellation', payload, ...reason, submit: true, requestVersion }, present.key)
      }
    })
    if (done) {
      finish(current, source, 'submitted')
    }
  }

  const discardDraft = async () => {
    const draft = source?.draft
    if (draft && (await run('draft', async () => void (await service.withdraw(draft.id, draft.version))))) {
      setEntered(null)
      setErrors({})
      attempt.current = null
      loaded.refresh()
    }
  }

  return {
    loaded,
    source,
    form: current,
    dirty,
    errors,
    error,
    busy,
    confirming,
    change,
    saveDraft: () => void saveDraft(),
    review: () => void review(),
    submit: () => void submit(),
    cancelReview: () => {
      setConfirming(null)
      setError(null)
    },
    discardDraft,
  }
}

export type CancelState = ReturnType<typeof useCancelRequest>
