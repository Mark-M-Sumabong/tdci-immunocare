import { useEffect, useRef, useState } from 'react'
import { monthOf } from '../../../../../components/calendar/calendarDates.ts'
import { useRefreshOnReturn } from '../../../../../hooks/useRefreshOnReturn.ts'
import { useLoad } from '../../useRequestDetail.ts'
import { classifyActionProblem } from '../actionProblems.ts'
import { at } from '../actionText.ts'
import type { ChangeRequestService } from '../changeRequestService.ts'
import type { ChangeRequest, RescheduleOptions, ReschedulePreview } from '../types.ts'
import { hasNewSlot, initialForm, keepLast, payloadOf, sameForm, slotLost, validateForm, type RescheduleErrors, type RescheduleFormState } from './rescheduleForm.ts'

export type RescheduleSource = { options: RescheduleOptions; draft: ChangeRequest | null }

/** One attempt at sending: the same content keeps its key, so a retry after no answer never applies it twice. */
type Attempt = { body: string; key: string; draftVersion?: number }

type Busy = 'draft' | 'check' | 'submit'

const ERROR_FIELDS = ['clinicId', 'appointmentDate', 'appointmentStartTime', 'reasonCode', 'reasonText', 'impact']

/** How long choosing pauses before the server is asked what the move would do. */
const PREVIEW_DELAY_MS = 400

/** The calendar loads again this often while the page is visible, so a slot someone else takes disappears. */
const AVAILABILITY_INTERVAL_MS = 60_000

type Options = {
  requestId: number
  /** The request's version on screen; null while it loads. */
  version: number | null
  enabled: boolean
  service: ChangeRequestService
  /** A finished step: sent for approval, or kept as a draft. */
  onDone: (what: 'submitted' | 'draft') => void
  /** The request or the change moved on: the page loads again, keeping what the viewer chose. */
  onChanged: () => void
}

/** The Reschedule page's form: the clinic's live calendar, the impact check, Save as Draft and Submit. */
export function useReschedule({ requestId, version, enabled, service, onDone, onChanged }: Options) {
  const lastLoadedAt = useRef(0)
  const load = useRef({ source: keepLast<RescheduleSource>(), month: keepLast<RescheduleOptions>() })
  const loaded = useLoad<RescheduleSource>(`reschedule-form:${requestId}`, enabled, (signal) => load.current.source(String(requestId), async () => {
    const [options, drafts] = await Promise.all([service.rescheduleOptions(requestId, {}, signal), service.list(requestId, 'Reschedule', signal)])
    const draft = drafts.items.find((item) => item.status === 'Draft')
    lastLoadedAt.current = Date.now()
    return { options, draft: draft ? await service.get(draft.id, signal) : null }
  }))
  const source = loaded.state.kind === 'loaded' ? loaded.state.value : null
  const held = source?.options.schedule.current ?? null
  const heldClinicId = held?.clinicId ?? null

  // What the viewer chose; null until then. After saving, the server's draft takes its place.
  const [entered, setEntered] = useState<{ form: RescheduleFormState; savedFrom?: RescheduleSource } | null>(null)
  const [chosenMonth, setChosenMonth] = useState<string | null>(null)
  const [errors, setErrors] = useState<RescheduleErrors>({})
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState<Busy | null>(null)
  const [confirming, setConfirming] = useState<ReschedulePreview | null>(null)
  const [checked, setChecked] = useState<{ key: string; preview: ReschedulePreview | null; errors: RescheduleErrors; error: string | null } | null>(null)
  const [recheck, setRecheck] = useState(0)
  const running = useRef(false)
  const attempt = useRef<Attempt | null>(null)

  const initial = source ? initialForm(source.draft, heldClinicId) : null
  const saved = entered?.savedFrom !== undefined
  const current = entered && (!saved || entered.savedFrom === source) ? entered.form : initial
  const dirty = !saved && current !== null && initial !== null && !sameForm(current, initial)

  // The month on screen: the first load's, unless another clinic or month was chosen.
  const first = source?.options ?? null
  const clinicId = current?.clinicId ?? heldClinicId
  const month = chosenMonth ?? (current?.date ? monthOf(current.date) : (first?.schedule.month ?? ''))
  const elsewhere = first !== null && (clinicId !== first.schedule.clinic.id || month !== first.schedule.month)
  const other = useLoad<RescheduleOptions>(`reschedule-month:${requestId}:${clinicId}:${month}`, enabled && elsewhere, (signal) => load.current.month(`${requestId}:${clinicId}:${month}`, async () => {
    const options = await service.rescheduleOptions(requestId, { clinicId: clinicId ?? undefined, month }, signal)
    lastLoadedAt.current = Date.now()
    return options
  }))
  const calendar = elsewhere ? (other.state.kind === 'loaded' ? other.state.value : null) : first
  const refreshCalendar = elsewhere ? other.refresh : loaded.refresh

  const latestRefresh = useRef(refreshCalendar)
  useEffect(() => {
    latestRefresh.current = refreshCalendar
  })
  useRefreshOnReturn(enabled, refreshCalendar, lastLoadedAt)
  useEffect(() => {
    if (!enabled) {
      return
    }
    const timer = window.setInterval(() => {
      if (document.visibilityState === 'visible') {
        latestRefresh.current()
      }
    }, AVAILABILITY_INTERVAL_MS)
    return () => window.clearInterval(timer)
  }, [enabled])

  const payload = current ? payloadOf(current, heldClinicId) : null
  const payloadText = JSON.stringify(payload)
  const choosing = current !== null && hasNewSlot(current, held)
  const lost = current !== null && calendar !== null && slotLost(current, calendar, heldClinicId)
  // Asked again when the slot changes, when it is taken while the page is open, and on request.
  const previewKey = choosing ? `${payloadText}:${lost}:${recheck}` : null

  useEffect(() => {
    if (previewKey === null) {
      return
    }
    const controller = new AbortController()
    const timer = setTimeout(() => {
      service.previewReschedule(requestId, JSON.parse(payloadText), controller.signal).then(
        (preview) => setChecked({ key: previewKey, preview, errors: {}, error: null }),
        (problem: unknown) => {
          if (!controller.signal.aborted) {
            const outcome = classifyActionProblem(problem, ERROR_FIELDS)
            setChecked({ key: previewKey, preview: null, errors: outcome.fieldErrors, error: outcome.message })
          }
        },
      )
    }, PREVIEW_DELAY_MS)
    return () => {
      clearTimeout(timer)
      controller.abort()
    }
  }, [previewKey, payloadText, requestId, service])

  const fresh = checked !== null && checked.key === previewKey
  const impact = {
    // The last answer stays on screen while the next one loads.
    preview: choosing ? (checked?.preview ?? null) : null,
    checking: choosing && !fresh,
    error: choosing && fresh ? checked.error : null,
  }

  const change = (values: Partial<RescheduleFormState>, cleared: (keyof RescheduleErrors)[]) => {
    if (!current) {
      return
    }
    setEntered({ form: { ...current, ...values } })
    setErrors((present) => Object.fromEntries(Object.entries(present).filter(([field]) => !cleared.includes(field as keyof RescheduleErrors))))
    setError(null)
  }
  const setSlot = (date: string | null, time: string | null) => {
    // Stays on the month being browsed.
    setChosenMonth(month)
    change({ date, time }, ['appointmentDate', 'appointmentStartTime'])
  }
  const setClinic = (next: number | null) => {
    setChosenMonth(month)
    change({ clinicId: next === heldClinicId ? null : next, date: null, time: null }, ['clinicId', 'appointmentDate', 'appointmentStartTime'])
  }
  const setReason = (part: 'reasonCode' | 'reasonText', value: string) => change({ [part]: value }, [part, 'reasonText'])

  const checkAvailability = () => {
    refreshCalendar()
    setRecheck((count) => count + 1)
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
      const { impact: failedCheck, ...fieldErrors } = outcome.fieldErrors
      if (!outcome.keepKey) {
        attempt.current = null
      }
      setErrors(fieldErrors)
      if (failedCheck !== undefined) {
        // Taken, or no longer allowed, since the preview: show the calendar and the checks as they are now.
        setError(at('reschedule.problems.checks'))
        checkAvailability()
      } else {
        setError(outcome.message ?? (Object.keys(fieldErrors).length > 0 ? at('edit.checkFields') : null))
      }
      if (outcome.changed) {
        loaded.refresh()
        onChanged()
      }
      // The confirmation was for something that can't be sent any more; after no answer it stays, to try again.
      if (!outcome.keepKey) {
        setConfirming(null)
      }
      return false
    } finally {
      running.current = false
      setBusy(null)
    }
  }

  const reasonInput = (form: RescheduleFormState) => ({ reasonCode: form.reasonCode || null, reasonText: form.reasonText.trim() || null })

  const saveDraft = async () => {
    if (!source || !current || !payload) {
      return
    }
    const done = await run('draft', async () => {
      if (source.draft) {
        await service.updateDraft(source.draft.id, { version: source.draft.version, payload, ...reasonInput(current) })
      } else {
        await service.create(requestId, { kind: 'Reschedule', payload, ...reasonInput(current), submit: false, requestVersion: null }, crypto.randomUUID())
      }
    })
    if (done) {
      setEntered({ form: current, savedFrom: source })
      attempt.current = null
      loaded.refresh()
      onDone('draft')
    }
  }

  /** Submit Reschedule Request: checks once more, then asks before anything is sent. */
  const review = async () => {
    if (!source || !current || !payload) {
      return
    }
    const problems = validateForm(current, held)
    setErrors(problems)
    if (Object.keys(problems).length > 0) {
      setError(at('edit.checkFields'))
      return
    }
    await run('check', async () => {
      const preview = await service.previewReschedule(requestId, payload)
      if (previewKey !== null) {
        setChecked({ key: previewKey, preview, errors: {}, error: null })
      }
      if (preview.changePending) {
        setError(at('edit.changePending'))
        onChanged()
      } else if (preview.version !== version) {
        // Changed since the page loaded: show the request as it is now first.
        setError(at('problems.changed'))
        loaded.refresh()
        onChanged()
      } else if (!preview.canSubmit) {
        setError(at('reschedule.problems.checks'))
        refreshCalendar()
      } else {
        setConfirming(preview)
      }
    })
  }

  const submit = async () => {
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
        await service.create(requestId, { kind: 'Reschedule', payload, ...reason, submit: true, requestVersion }, present.key)
      }
    })
    if (done) {
      setConfirming(null)
      setEntered({ form: current, savedFrom: source })
      attempt.current = null
      loaded.refresh()
      onDone('submitted')
    }
  }

  const discardDraft = async () => {
    const draft = source?.draft
    if (draft && (await run('draft', async () => void (await service.withdraw(draft.id, draft.version))))) {
      setEntered(null)
      setChosenMonth(null)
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
    held,
    calendar,
    calendarLoading: elsewhere && other.state.kind === 'loading',
    calendarError: elsewhere && other.state.kind === 'error' ? other.state.message : null,
    month,
    lost,
    impact,
    errors: { ...(choosing && fresh ? checked.errors : {}), ...errors },
    error,
    busy,
    confirming,
    setMonth: setChosenMonth,
    setSlot,
    setClinic,
    setReason,
    checkAvailability,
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

export type RescheduleState = ReturnType<typeof useReschedule>
