import { useEffect, useRef, useState } from 'react'
import { appPaths, navigate } from '../../../routes/appRoute.ts'
import { ApiProblem, describeProblem } from '../../medical-requests/services/http.ts'
import type { FieldErrors } from '../../medical-requests/types/medicalRequest.ts'
import type { RecordWizardServices } from '../services/index.ts'
import { checkStep, hasErrors, isUntouched, mergeValues, stepOfValue, stepsOf, stepValues, valuesOf, type RecordValues, type WizardStart } from './recordForm.ts'
import { SAVED_STEPS, type RecordDraft, type SavedStep, type WizardMode } from './types.ts'
import { ct } from './wizardText.ts'

/** Something about the whole draft, shown above the step. */
export type WizardProblem = {
  /**
   * `stale`: changed in another window, so reload it. `outdated`: the record being updated was replaced, so start again.
   * `exists`: there is a record already. `no-record`: there is nothing to update yet. `gone`: not available any more.
   */
  kind: 'fields' | 'stale' | 'outdated' | 'exists' | 'no-record' | 'gone' | 'error'
  text: string
  /** With `exists`: the record's number. */
  record?: string
}

export type WizardBusy = 'loading' | 'saving' | 'discarding' | null

export type RecordWizard = {
  mode: WizardMode
  /** Null until a crew member is chosen. */
  draft: RecordDraft | null
  /** Null without a draft. */
  values: RecordValues | null
  setValue: <K extends keyof RecordValues>(key: K, value: RecordValues[K]) => void
  errors: FieldErrors
  /** Whether a step has changes the server doesn't have. */
  unsaved: boolean
  busy: WizardBusy
  problem: WizardProblem | null
  setProblem: (problem: WizardProblem | null) => void
  /** When the draft was last saved in this visit. */
  savedAt: Date | null
  /** Starts, or continues, the crew member's draft. */
  choose: (crewId: number) => void
  /**
   * Saves `step` with every other changed step. `complete` refuses missing fields; Save as Draft doesn't. Answers the
   * step to fix when it failed on a field.
   */
  save: (step: SavedStep | null, complete: boolean, patch?: Partial<RecordValues>) => Promise<{ saved: boolean; fix: SavedStep | null }>
  /** A change with an endpoint of its own (a certificate or a file). Throws what went wrong with it. */
  change: (work: (draft: RecordDraft) => Promise<RecordDraft>) => Promise<void>
  reload: () => void
  /** Deletes the draft. */
  discard: () => Promise<boolean>
  /** Back to choosing the crew member; the draft stays unless nothing was entered. */
  leaveDraft: () => Promise<void>
}

const NONE: ReadonlySet<SavedStep> = new Set()

export function problemOf(error: unknown): WizardProblem {
  if (error instanceof ApiProblem) {
    if (error.code === 'stale-version') return { kind: 'stale', text: ct('problems.stale') }
    if (error.code === 'stale-record') return { kind: 'outdated', text: ct('problems.outdated') }
    if (error.code === 'record-exists') {
      return { kind: 'exists', text: ct('problems.exists', { record: error.existingRecord?.recordNumber ?? '' }), record: error.existingRecord?.recordNumber }
    }
    if (error.kind === 'not-found') return { kind: 'gone', text: ct('problems.gone') }
    if (error.fieldErrors.entryId?.length) return { kind: 'no-record', text: ct('problems.noRecord') }
    const first = Object.values(error.fieldErrors).find((messages) => messages?.length)?.[0]
    if (first) return { kind: 'error', text: first }
  }
  return { kind: 'error', text: ct('problems.failed', { message: describeProblem(error) }) }
}

/** The wizard's draft: opening, editing and saving it. `onOpened` hears about each one that is opened or reloaded. */
export function useRecordWizard(
  start: WizardStart,
  services: RecordWizardServices,
  today: string,
  onOpened: (draft: RecordDraft) => void,
  /** False for a dialog: the address stays its page's. */
  ownsAddress = true,
): RecordWizard {
  type Ask = { draftId: number } | { mode: WizardMode; crewId: number; entryId: number | null }
  const [ask, setAsk] = useState<{ what: Ask } | null>(() =>
    start.draftId !== null
      ? { what: { draftId: start.draftId } }
      : start.crewId
        ? { what: { mode: start.mode, crewId: start.crewId, entryId: start.entryId } }
        : null,
  )
  const [draft, setDraft] = useState<RecordDraft | null>(null)
  const [values, setValues] = useState<RecordValues | null>(null)
  const [unsaved, setUnsaved] = useState<ReadonlySet<SavedStep>>(NONE)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [busy, setBusy] = useState<WizardBusy>(ask ? 'loading' : null)
  const [problem, setProblem] = useState<WizardProblem | null>(null)
  const [savedAt, setSavedAt] = useState<Date | null>(null)
  const mode = draft?.mode ?? (start.draftId === null ? start.mode : 'create')

  const opened = useRef(onOpened)
  useEffect(() => {
    opened.current = onOpened
  })

  useEffect(() => {
    if (!ask) return undefined
    const controller = new AbortController()
    const { what } = ask
    const answer =
      'draftId' in what ? services.drafts.get(what.draftId, controller.signal) : services.drafts.start(what.mode, what.crewId, what.entryId, controller.signal)
    answer.then(
      (view) => {
        if (controller.signal.aborted) return
        setDraft(view)
        setValues(valuesOf(view))
        setUnsaved(NONE)
        setErrors({})
        setProblem(null)
        setBusy(null)
        opened.current(view)
      },
      (error: unknown) => {
        if (controller.signal.aborted) return
        setProblem(problemOf(error))
        setBusy(null)
      },
    )
    return () => controller.abort()
  }, [ask, services])

  // The draft's address, so a reload opens it again. Replaced, not added: Back leaves the wizard.
  const draftId = draft?.id ?? null
  useEffect(() => {
    if (ownsAddress && draftId !== null) window.history.replaceState(null, '', appPaths.crewRecordNew({ draftId }))
  }, [ownsAddress, draftId])

  const open = (what: Ask) => {
    setBusy('loading')
    setProblem(null)
    setAsk({ what })
  }

  const setValue: RecordWizard['setValue'] = (key, value) => {
    setValues((current) => (current ? { ...current, [key]: value } : current))
    setUnsaved((current) => new Set(current).add(stepOfValue(key)))
    // The clinic's error is under the API's name for it.
    const field = key === 'clinic' ? 'clinicId' : key
    setErrors((current) => (current[field] ? { ...current, [field]: undefined } : current))
  }

  const save: RecordWizard['save'] = async (step, complete, patch = {}) => {
    if (!draft || !values) return { saved: false, fix: null }
    const typed = { ...values, ...patch }
    const own = stepsOf(draft.mode)
    const steps = SAVED_STEPS.filter((id) => own.includes(id) && (id === step || unsaved.has(id)))
    for (const id of steps) {
      const found = checkStep(id, typed, draft, today)
      // A draft may have gaps, but a withdrawal without its reason can't be stored.
      const wrong: FieldErrors = complete ? found : found.withdrawals ? { withdrawals: found.withdrawals } : {}
      if (hasErrors(wrong)) {
        setErrors(wrong)
        setProblem({ kind: 'fields', text: ct('problems.fields') })
        return { saved: false, fix: id }
      }
    }

    setBusy('saving')
    setProblem(null)
    let current = draft
    let left = new Set(unsaved)
    let saving: SavedStep | null = null
    try {
      for (saving of steps) {
        current = await services.drafts.saveStep(current.id, saving, current.version, stepValues(saving, typed), complete)
        left = new Set([...left].filter((id) => id !== saving))
        setDraft(current)
        setUnsaved(left)
        setValues(mergeValues(current, typed, left))
      }
      setErrors({})
      setSavedAt(new Date())
      return { saved: true, fix: null }
    } catch (error) {
      if (error instanceof ApiProblem && error.kind === 'validation' && hasErrors(error.fieldErrors)) {
        setErrors(error.fieldErrors)
        setProblem({ kind: 'fields', text: ct('problems.fields') })
        return { saved: false, fix: saving }
      }
      setProblem(problemOf(error))
      return { saved: false, fix: null }
    } finally {
      setBusy(null)
    }
  }

  const change: RecordWizard['change'] = async (work) => {
    if (!draft) return
    setBusy('saving')
    setProblem(null)
    try {
      const next = await work(draft)
      setDraft(next)
      setValues((typed) => (typed ? mergeValues(next, typed, unsaved) : valuesOf(next)))
      setErrors((current) => (current.certificates ? { ...current, certificates: undefined } : current))
      setSavedAt(new Date())
    } catch (error) {
      const found = problemOf(error)
      if (found.kind !== 'error') setProblem(found)
      throw error
    } finally {
      setBusy(null)
    }
  }

  const discard = async () => {
    if (!draft) return false
    setBusy('discarding')
    try {
      await services.drafts.discard(draft.id)
      setUnsaved(NONE)
      return true
    } catch (error) {
      setProblem(problemOf(error))
      return false
    } finally {
      setBusy(null)
    }
  }

  return {
    mode,
    draft,
    values,
    setValue,
    errors,
    unsaved: unsaved.size > 0,
    busy,
    problem,
    setProblem,
    savedAt,
    choose: (crewId) => open({ mode, crewId, entryId: null }),
    save,
    change,
    reload: () => {
      if (draft) open({ draftId: draft.id })
      else if (ask) open(ask.what)
    },
    discard,
    leaveDraft: async () => {
      if (draft && values && unsaved.size === 0 && isUntouched(draft, values) && !(await discard())) return
      // The page starts afresh at this address; with unsaved changes it asks first.
      navigate(appPaths.crewRecordNew({ mode }), { replace: true })
    },
  }
}
