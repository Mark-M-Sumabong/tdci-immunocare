import { useCallback, useEffect, useState } from 'react'
import { t } from '../../../../i18n/i18n.ts'
import { ApiProblem } from '../../services/index.ts'
import { describeProblem } from '../../services/http.ts'
import type { DraftView, FieldErrors } from '../../types/medicalRequest.ts'
import { writeDraftIdToUrl } from '../draftUrl.ts'
import { focusFirstError, validateRequestDetails } from '../steps/RequestDetailsStep/requestDetailsSchema.ts'
import { toDraftInput, type RequestDetailsValues } from './formModel.ts'
import { useMedicalRequestForm } from './MedicalRequestFormContext.ts'

/** Something the user must know about the draft, shown above the step. */
export type DraftProblem =
  | { kind: 'fix-fields'; message: string }
  /** Someone saved the draft since it was loaded: offer to reload it. */
  | { kind: 'stale-version'; message: string }
  | { kind: 'not-a-draft'; message: string }
  | { kind: 'not-found'; message: string }
  /** The role doesn't allow creating requests: the save actions are hidden. */
  | { kind: 'forbidden'; message: string }
  | { kind: 'error'; message: string }

export type DraftSaving = {
  /** True while a reopened draft loads. */
  loading: boolean
  saving: boolean
  /** When the draft was last saved in this visit. */
  savedAt: Date | null
  problem: DraftProblem | null
  dismissProblem: () => void
  /** Checks Step 1, then creates or updates the draft. Resolves true when it was saved. */
  save: () => Promise<boolean>
  /** Loads the saved draft again (after a stale-version conflict), dropping unsaved changes. */
  reload: () => void
}

/** The form values of a stored draft. The crew member is rebuilt from its display name (all the screen needs). */
export function valuesFromDraft(view: DraftView): RequestDetailsValues {
  return {
    requestType: view.requestType,
    requestTypeOtherText: view.requestTypeOtherText ?? '',
    crewMember: { id: view.crewMember.id, displayName: view.crewMember.displayName, employeeNumber: '', familyName: '', givenName: '', position: '' },
    purposeId: view.purpose.id,
    deploymentId: view.deployment?.id ?? null,
    priority: view.priority,
    requestingUnitId: view.requestingUnit.id,
    targetCompletionDate: view.targetCompletionDate,
    remarks: view.remarks ?? '',
  }
}

function countFields(errors: FieldErrors): number {
  return Object.values(errors).filter((messages) => messages && messages.length > 0).length
}

/**
 * Saving and reopening the draft. Step 1 is checked in the browser first (the same rules as the API); the API's
 * answer then decides: field errors land on their fields, a stale version offers a reload, and the draft's id goes
 * into the address so a page reload reopens it.
 */
export function useDraftSaving(initialDraftId: number | null): DraftSaving {
  const form = useMedicalRequestForm()
  const { services, resetValues, setSaved, setErrors, draft } = form
  const [loading, setLoading] = useState(initialDraftId !== null)
  const [saving, setSaving] = useState(false)
  const [savedAt, setSavedAt] = useState<Date | null>(null)
  const [problem, setProblem] = useState<DraftProblem | null>(null)
  const [loadRequest, setLoadRequest] = useState<{ id: number; attempt: number } | null>(
    initialDraftId === null ? null : { id: initialDraftId, attempt: 0 },
  )

  // Load (or reload) a draft.
  useEffect(() => {
    if (loadRequest === null) {
      return
    }
    const controller = new AbortController()
    services.drafts.get(loadRequest.id, controller.signal).then(
      (view) => {
        resetValues(valuesFromDraft(view))
        setSaved({ id: view.id, requestNumber: view.requestNumber, status: view.status, version: view.version })
        setProblem(null)
        setLoading(false)
      },
      (error: unknown) => {
        if (controller.signal.aborted) {
          return
        }
        setLoading(false)
        setProblem(
          error instanceof ApiProblem && error.kind === 'not-found'
            ? { kind: 'not-found', message: t('medicalRequests.create.problems.notFound') }
            : { kind: 'error', message: t('medicalRequests.create.problems.loadFailed', { message: describeProblem(error) }) },
        )
      },
    )
    return () => controller.abort()
    // resetValues and setSaved change with every form render; the request is what decides a new load.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [loadRequest, services])

  // Keep the saved draft's id in the address while this page is open.
  const draftId = draft?.id ?? null
  useEffect(() => {
    if (draftId === null) {
      return
    }
    writeDraftIdToUrl(draftId)
    return () => writeDraftIdToUrl(null)
  }, [draftId])

  const showFieldErrors = useCallback(
    (errors: FieldErrors) => {
      setErrors(errors)
      setProblem({ kind: 'fix-fields', message: t('medicalRequests.create.problems.fixFields', { count: Math.max(countFields(errors), 1) }) })
      // After the errors render, put the keyboard on the first one.
      requestAnimationFrame(() => focusFirstError(errors))
    },
    [setErrors],
  )

  const save = useCallback(async (): Promise<boolean> => {
    const clientErrors = validateRequestDetails(form.values, form.today)
    if (countFields(clientErrors) > 0) {
      showFieldErrors(clientErrors)
      return false
    }

    setSaving(true)
    setProblem(null)
    try {
      const input = toDraftInput(form.values)
      const saved = form.draft
        ? await services.drafts.update(form.draft.id, input, form.draft.version)
        : await services.drafts.create(input)
      setSaved({ id: saved.id, requestNumber: saved.requestNumber, status: saved.status, version: saved.version })
      setErrors({})
      setSavedAt(new Date())
      return true
    } catch (error) {
      if (!(error instanceof ApiProblem)) {
        setProblem({ kind: 'error', message: t('medicalRequests.create.problems.saveFailed', { message: describeProblem(error) }) })
      } else if (error.kind === 'validation') {
        showFieldErrors(error.fieldErrors)
      } else if (error.kind === 'conflict' && error.conflictCode === 'stale-version') {
        setProblem({ kind: 'stale-version', message: t('medicalRequests.create.problems.staleVersion') })
      } else if (error.kind === 'conflict') {
        setProblem({ kind: 'not-a-draft', message: t('medicalRequests.create.problems.notADraft') })
      } else if (error.kind === 'not-found') {
        setProblem({ kind: 'not-found', message: t('medicalRequests.create.problems.notFound') })
      } else if (error.kind === 'forbidden') {
        setProblem({ kind: 'forbidden', message: t('medicalRequests.create.problems.forbidden') })
      } else {
        setProblem({ kind: 'error', message: t('medicalRequests.create.problems.saveFailed', { message: error.message }) })
      }
      return false
    } finally {
      setSaving(false)
    }
  }, [form.values, form.today, form.draft, services, setSaved, setErrors, showFieldErrors])

  return {
    loading,
    saving,
    savedAt,
    problem,
    dismissProblem: () => setProblem(null),
    save,
    reload: () => {
      if (draft) {
        setLoading(true)
        setLoadRequest((previous) => ({ id: draft.id, attempt: (previous?.attempt ?? 0) + 1 }))
      }
    },
  }
}
