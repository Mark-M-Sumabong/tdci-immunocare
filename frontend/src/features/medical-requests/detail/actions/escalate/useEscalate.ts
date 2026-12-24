import { useRef, useState } from 'react'
import { useRefreshOnReturn } from '../../../../../hooks/useRefreshOnReturn.ts'
import { useLoad } from '../../useRequestDetail.ts'
import { classifyActionProblem } from '../actionProblems.ts'
import { at } from '../actionText.ts'
import type { ChangeRequestService } from '../changeRequestService.ts'
import { keepLast } from '../reschedule/rescheduleForm.ts'
import type { ChangeReason, ChangeRequest, EscalationPreview } from '../types.ts'
import { initialForm, payloadOf, sameForm, validateForm, type EscalationErrors, type EscalationFormState } from './escalationForm.ts'

export type EscalateSource = { preview: EscalationPreview; reasons: ChangeReason[]; draft: ChangeRequest | null }

/** One attempt at sending: the same content keeps its key, so a retry after no answer never escalates twice. */
type Attempt = { body: string; key: string; draftVersion?: number }

type Busy = 'draft' | 'check' | 'submit'

const ERROR_FIELDS = ['level', 'priority', 'reasonCode', 'reasonText']

type Options = {
  requestId: number
  /** The request's version on screen; null while it loads. */
  version: number | null
  enabled: boolean
  service: ChangeRequestService
  /** A finished step: the escalation is open, or kept as a draft. */
  onDone: (what: 'escalated' | 'draft') => void
  /** The request or the escalation moved on: the page loads again, keeping what the viewer entered. */
  onChanged: () => void
}

/** The Escalate page's form: the matrix with its people and deadlines, the impact now, Save as Draft and Submit. */
export function useEscalate({ requestId, version, enabled, service, onDone, onChanged }: Options) {
  const lastLoadedAt = useRef(0)
  const load = useRef(keepLast<EscalateSource>())
  const loaded = useLoad<EscalateSource>(`escalate-form:${requestId}`, enabled, (signal) =>
    load.current(String(requestId), async () => {
      const [preview, reasons, drafts] = await Promise.all([
        service.previewEscalation(requestId, signal),
        service.reasons('escalation', signal),
        service.list(requestId, 'Escalation', signal),
      ])
      const draft = drafts.items.find((item) => item.status === 'Draft')
      lastLoadedAt.current = Date.now()
      return { preview, reasons: reasons.items, draft: draft ? await service.get(draft.id, signal) : null }
    }),
  )
  // The deadlines count from now, so they move while the page is left open.
  useRefreshOnReturn(enabled, loaded.refresh, lastLoadedAt)
  const source = loaded.state.kind === 'loaded' ? loaded.state.value : null

  // What the viewer entered; null until then. After saving, the server's draft takes its place.
  const [entered, setEntered] = useState<{ form: EscalationFormState; savedFrom?: EscalateSource } | null>(null)
  const [errors, setErrors] = useState<EscalationErrors>({})
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState<Busy | null>(null)
  const [confirming, setConfirming] = useState<EscalationPreview | null>(null)
  const running = useRef(false)
  const attempt = useRef<Attempt | null>(null)

  const initial = source ? initialForm(source.draft, source.preview.levels) : null
  const saved = entered?.savedFrom !== undefined
  const current = entered && (!saved || entered.savedFrom === source) ? entered.form : initial
  const dirty = enabled && !saved && current !== null && initial !== null && !sameForm(current, initial)

  const change = (values: Partial<EscalationFormState>) => {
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

  const reasonInput = (form: EscalationFormState) => ({ reasonCode: form.reasonCode || null, reasonText: form.reasonText.trim() || null })

  const finish = (form: EscalationFormState, from: EscalateSource, what: 'escalated' | 'draft') => {
    setConfirming(null)
    setEntered({ form, savedFrom: from })
    attempt.current = null
    loaded.refresh()
    onDone(what)
  }

  const saveDraft = async () => {
    const payload = current && payloadOf(current)
    if (!source || !current || !payload) {
      return
    }
    const done = await run('draft', async () => {
      if (source.draft) {
        await service.updateDraft(source.draft.id, { version: source.draft.version, payload, ...reasonInput(current) })
      } else {
        await service.create(requestId, { kind: 'Escalation', payload, ...reasonInput(current), submit: false, requestVersion: null }, crypto.randomUUID())
      }
    })
    if (done) {
      finish(current, source, 'draft')
    }
  }

  /** Submit Escalation: checks once more, then asks before anyone is told. */
  const review = async () => {
    if (!source || !current) {
      return
    }
    const problems = validateForm(current, source.preview.levels)
    setErrors(problems)
    if (Object.keys(problems).length > 0) {
      setError(at('edit.checkFields'))
      return
    }
    await run('check', async () => {
      const preview = await service.previewEscalation(requestId)
      const now = validateForm(current, preview.levels)
      if (preview.escalationOpen) {
        setError(at('escalate.problems.open'))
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
    const payload = current && payloadOf(current)
    if (!source || !current || !payload || !confirming) {
      return
    }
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
        await service.create(requestId, { kind: 'Escalation', payload, ...reason, submit: true, requestVersion }, present.key)
      }
    })
    if (done) {
      finish(current, source, 'escalated')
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

export type EscalateState = ReturnType<typeof useEscalate>
