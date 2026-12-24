import { useEffect, useRef, useState } from 'react'
import { useLoad } from '../../useRequestDetail.ts'
import { classifyActionProblem } from '../actionProblems.ts'
import { at } from '../actionText.ts'
import type { ChangeRequestService } from '../changeRequestService.ts'
import type { ChangeReason, ChangeRequest, EditOptions, EditPayload, EditPreview } from '../types.ts'
import {
  EDITABLE_FIELDS,
  changedFields,
  initialForm,
  isMaterial,
  payloadOf,
  rebase,
  sameForm,
  validateForm,
  type EditErrors,
  type EditFormState,
  type EditableField,
} from './editForm.ts'

export type EditSource = { preview: EditPreview; options: EditOptions; reasons: ChangeReason[]; draft: ChangeRequest | null }

type Current = {
  source: EditSource
  form: EditFormState
  /** Saved as a draft: not unsaved any more, and replaced by what the server answers next. */
  saved?: boolean
}

/** One attempt at sending: the same content keeps its key, so a retry after no answer never applies it twice. */
type Attempt = { body: string; key: string; draftVersion?: number }

const ERROR_FIELDS = [...EDITABLE_FIELDS, 'reasonCode', 'reasonText']

/** How long typing pauses before the server is asked what the change would do. */
const PREVIEW_DELAY_MS = 400

type Options = {
  requestId: number
  enabled: boolean
  service: ChangeRequestService
  /** A finished step: applied at once, sent for approval, or kept as a draft. */
  onDone: (what: 'updated' | 'submitted' | 'draft') => void
  /** The request or the change moved on: the page loads again, keeping what the viewer typed. */
  onChanged: () => void
}

/** The Edit page's form: loading, the live preview, and Reset, Save as Draft and Update Request. */
export function useEditRequest({ requestId, enabled, service, onDone, onChanged }: Options) {
  const loaded = useLoad<EditSource>(`edit-form:${requestId}`, enabled, async (signal) => {
    const [preview, options, reasons, drafts] = await Promise.all([
      service.previewEdit(requestId, null, signal),
      service.editOptions(requestId, signal),
      service.reasons('edit', signal),
      service.list(requestId, 'Edit', signal),
    ])
    const draft = drafts.items.find((item) => item.status === 'Draft')
    return { preview, options, reasons: reasons.items, draft: draft ? await service.get(draft.id, signal) : null }
  })
  const source = loaded.state.kind === 'loaded' ? loaded.state.value : null

  const [current, setCurrent] = useState<Current | null>(null)
  const [errors, setErrors] = useState<EditErrors>({})
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState<'draft' | 'check' | 'submit' | null>(null)
  const [confirming, setConfirming] = useState<EditPreview | null>(null)
  const [checked, setChecked] = useState<{ source: EditSource; payload: string; preview: EditPreview | null; error: string | null } | null>(null)
  const running = useRef(false)
  const attempt = useRef<Attempt | null>(null)

  const initial = source ? initialForm(source.preview, source.draft) : null
  const form = !source || !initial ? null : formFor(current, source, initial)
  const fields = source?.preview.fields ?? []
  const dirty = form !== null && initial !== null && !(current?.saved && current.source === source) && !sameForm(form, initial)
  const changed = form ? changedFields(form.values, fields) : []
  const payload: EditPayload = form ? payloadOf(form.values, fields) : {}
  const payloadText = JSON.stringify(payload)

  // The live preview: what the change would do, asked again once typing pauses.
  useEffect(() => {
    if (!source || payloadText === '{}') {
      return
    }
    const controller = new AbortController()
    const timer = setTimeout(() => {
      service.previewEdit(requestId, JSON.parse(payloadText) as EditPayload, controller.signal).then(
        (preview) => setChecked({ source, payload: payloadText, preview, error: null }),
        (problem: unknown) => {
          if (!controller.signal.aborted) {
            const { message, fieldErrors } = classifyActionProblem(problem, [])
            setChecked({ source, payload: payloadText, preview: null, error: message ?? Object.values(fieldErrors)[0] ?? null })
          }
        },
      )
    }, PREVIEW_DELAY_MS)
    return () => {
      clearTimeout(timer)
      controller.abort()
    }
  }, [source, payloadText, requestId, service])

  const unchanged = payloadText === '{}'
  const fresh = checked !== null && checked.source === source && checked.payload === payloadText
  const effect = source
    ? {
        // The last answer stays on screen while the next one loads.
        preview: unchanged ? source.preview : checked?.source === source ? (checked.preview ?? source.preview) : source.preview,
        checking: !unchanged && !fresh,
        error: !unchanged && fresh ? checked.error : null,
      }
    : null
  // The server's own problems show under their field as soon as the preview knows them.
  const serverErrors: EditErrors = {}
  if (!unchanged && fresh && checked.preview) {
    for (const field of checked.preview.fields) {
      if (field.problem && (EDITABLE_FIELDS as readonly string[]).includes(field.field)) {
        serverErrors[field.field as EditableField] = field.problem
      }
    }
  }

  const change = (next: (form: EditFormState) => EditFormState, cleared: (keyof EditErrors)[]) => {
    if (!source || !form) {
      return
    }
    setCurrent({ source, form: next(form) })
    setErrors((present) => Object.fromEntries(Object.entries(present).filter(([field]) => !cleared.includes(field as keyof EditErrors))))
    setError(null)
  }
  const setValue = (field: EditableField, value: string) =>
    // The share belongs to the coverage: choosing another type clears its message too.
    change((present) => ({ ...present, values: { ...present.values, [field]: value } }), field === 'coverageType' ? [field, 'companySharePercent'] : [field])
  const setReason = (part: 'reasonCode' | 'reasonText', value: string) => change((present) => ({ ...present, [part]: value }), [part, 'reasonText'])

  const reset = () => {
    setCurrent(null)
    setErrors({})
    setError(null)
    attempt.current = null
  }

  /** Runs one command at a time and shows its refusal; true when it went through. */
  const run = async (kind: 'draft' | 'check' | 'submit', command: () => Promise<void>): Promise<boolean> => {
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
      if (!outcome.keepKey) {
        attempt.current = null
      }
      setError(outcome.message ?? (Object.keys(outcome.fieldErrors).length > 0 ? at('edit.checkFields') : null))
      setErrors(outcome.fieldErrors)
      if (outcome.changed) {
        loaded.refresh()
        onChanged()
      }
      return false
    } finally {
      running.current = false
      setBusy(null)
    }
  }

  const reasonInput = () => ({ reasonCode: form?.reasonCode || null, reasonText: form?.reasonText.trim() || null })
  const refuse = (problems: EditErrors) => {
    setErrors(problems)
    setError(Object.keys(problems).length > 0 ? at('edit.checkFields') : null)
    return Object.keys(problems).length > 0
  }

  const saveDraft = async () => {
    if (!source || !form || refuse(validateForm(form, fields, true))) {
      return
    }
    const done = await run('draft', async () => {
      if (source.draft) {
        await service.updateDraft(source.draft.id, { version: source.draft.version, payload, ...reasonInput() })
      } else {
        await service.create(requestId, { kind: 'Edit', payload, ...reasonInput(), submit: false, requestVersion: null }, crypto.randomUUID())
      }
    })
    if (done) {
      setCurrent({ source, form, saved: true })
      attempt.current = null
      loaded.refresh()
      onDone('draft')
    }
  }

  /** Update Request: asks the server once more, then shows what will change before anything is sent. */
  const review = async () => {
    if (!source || !form || refuse(validateForm(form, fields))) {
      return
    }
    await run('check', async () => {
      const preview = await service.previewEdit(requestId, payload)
      const problems = Object.fromEntries(preview.fields.flatMap((field) => (field.problem ? [[field.field, field.problem]] : [])))
      if (refuse(problems)) {
        return
      }
      if (!preview.hasChanges) {
        setError(at('edit.noChanges'))
      } else if (preview.changePending) {
        setError(at('edit.changePending'))
        onChanged()
      } else if (preview.version !== source.preview.version) {
        // Changed since the form loaded: show the new values first, with the viewer's own changes over them.
        setError(at('problems.changed'))
        loaded.refresh()
        onChanged()
      } else {
        setConfirming(preview)
      }
    })
  }

  const submit = async () => {
    if (!source || !confirming) {
      return
    }
    const reason = reasonInput()
    const requestVersion = confirming.version
    const body = JSON.stringify([payload, reason, requestVersion])
    const present = attempt.current?.body === body ? attempt.current : { body, key: crypto.randomUUID() }
    attempt.current = present
    let applied = false
    const done = await run('submit', async () => {
      if (source.draft) {
        // The draft first takes what is on screen, unless the last attempt already saved it and got no answer after.
        const version = present.draftVersion ?? (await service.updateDraft(source.draft.id, { version: source.draft.version, payload, ...reason })).version
        present.draftVersion = version
        applied = (await service.submit(source.draft.id, { version, requestVersion }, present.key)).status === 'Applied'
      } else {
        applied = (await service.create(requestId, { kind: 'Edit', payload, ...reason, submit: true, requestVersion }, present.key)).status === 'Applied'
      }
    })
    if (done) {
      setConfirming(null)
      setCurrent({ source, form: form!, saved: true })
      attempt.current = null
      loaded.refresh()
      onDone(applied ? 'updated' : 'submitted')
    }
  }

  const discardDraft = async () => {
    const draft = source?.draft
    if (!draft) {
      return
    }
    if (await run('draft', async () => void (await service.withdraw(draft.id, draft.version)))) {
      reset()
      loaded.refresh()
    }
  }

  return {
    loaded,
    source,
    form,
    dirty,
    changed,
    material: isMaterial(changed, fields),
    effect,
    errors: { ...serverErrors, ...errors },
    error,
    busy,
    confirming,
    setValue,
    setReason,
    reset,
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

export type EditRequestState = ReturnType<typeof useEditRequest>

/** The form for this load: a new load keeps what the viewer had changed; a saved one starts again from the server's. */
function formFor(current: Current | null, source: EditSource, initial: EditFormState): EditFormState {
  if (!current) {
    return initial
  }
  if (current.source === source) {
    return current.form
  }
  return current.saved ? initial : rebase(current.form, initialForm(current.source.preview, current.source.draft), initial)
}
