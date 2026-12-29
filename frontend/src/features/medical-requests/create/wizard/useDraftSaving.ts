import { useEffect, useRef, useState } from 'react'
import { t } from '../../../../i18n/i18n.ts'
import { appPaths, navigate } from '../../../../routes/appRoute.ts'
import { ApiProblem } from '../../services/index.ts'
import { describeProblem } from '../../services/http.ts'
import { FieldKey, type DraftInput, type DraftSaved, type DraftView, type FieldErrors, type ServiceCoverageMode } from '../../types/medicalRequest.ts'
import { writeDraftIdToUrl } from '../draftUrl.ts'
import { focusFirstError, validateRequestDetails } from '../steps/RequestDetailsStep/requestDetailsSchema.ts'
import { validateClinicSchedule } from '../steps/ClinicScheduleStep/clinicScheduleSchema.ts'
import { validateReviewAttach } from '../steps/ReviewAttachStep/reviewAttachSchema.ts'
import { validateServiceCoverage } from '../steps/ServiceCoverageStep/serviceCoverageSchema.ts'
import {
  FORM_PARTS,
  toClinicScheduleInput,
  toDraftInput,
  toServiceCoverageInput,
  type DraftIdentity,
  type FormPart,
  type MedicalRequestValues,
} from './formModel.ts'
import { useMedicalRequestForm, type Renewal } from './MedicalRequestFormContext.ts'

/** Something the user must know about the draft, shown above the step. */
export type DraftProblem =
  | { kind: 'fix-fields'; message: string }
  /** Step 4's Next: a readiness rule failed (the Submission Readiness panel shows which). */
  | { kind: 'not-ready'; message: string }
  /** Someone saved the draft since it was loaded: offer to reload it. */
  | { kind: 'stale-version'; message: string }
  | { kind: 'not-a-draft'; message: string }
  | { kind: 'not-found'; message: string }
  /** The role doesn't allow creating requests: the save actions are hidden. */
  | { kind: 'forbidden'; message: string }
  | { kind: 'error'; message: string }

/** The result of a save: on failure, the part whose fields need fixing (the wizard shows its step). */
export type SaveResult = { saved: true } | { saved: false; part: FormPart | null }

export type DraftSaving = {
  /** True while a reopened draft loads. */
  loading: boolean
  saving: boolean
  /** When the draft was last saved in this visit. */
  savedAt: Date | null
  /** For a draft made by a reopening: the cancelled request's number. */
  reopenedFrom: string | null
  problem: DraftProblem | null
  dismissProblem: () => void
  /**
   * Saves one part of the draft (the current step's), checked in `mode` (Step 1 always needs every required field).
   * Earlier parts with unsaved changes are saved first, in step order, since each step builds on the ones before.
   */
  save: (part: FormPart, mode: ServiceCoverageMode) => Promise<SaveResult>
  /** Loads the saved draft again (after a stale-version conflict), dropping unsaved changes and reloading the files. */
  reload: () => void
}

/** The form values of a stored draft. The crew member is rebuilt from its display name (all the screen needs). */
export function valuesFromDraft(view: DraftView): MedicalRequestValues {
  return {
    requestType: view.requestType,
    requestTypeOtherText: view.requestTypeOtherText ?? '',
    crewMember: {
      id: view.crewMember.id,
      displayName: view.crewMember.displayName,
      employeeNumber: view.crewMember.employeeNumber ?? '',
      familyName: '',
      givenName: '',
      position: '',
    },
    purposeId: view.purpose.id,
    deploymentId: view.deployment?.id ?? null,
    priority: view.priority,
    requestingUnitId: view.requestingUnit.id,
    targetCompletionDate: view.targetCompletionDate,
    remarks: view.remarks ?? '',
    serviceTypeIds: view.services.map((s) => s.serviceTypeId),
    otherServiceText: view.otherServiceText ?? '',
    package: view.package,
    coverageType: view.coverageType,
    companySharePercent: view.companySharePercent === null ? '' : String(view.companySharePercent),
    clinic: view.clinic,
    appointmentDate: view.appointmentDate ?? '',
    appointmentStartTime: view.appointmentStartTime ?? '',
    scheduleWarningsAcknowledged: view.scheduleWarningsAcknowledged,
  }
}

/** The record to renew goes with the draft's first save, and only for that record's crew member. */
export function withRenewal(input: DraftInput, renewal: Renewal | null): DraftInput {
  return renewal !== null && renewal.crewId === input.crewMemberId ? { ...input, renewsRecordId: renewal.recordId } : input
}

function countFields(errors: FieldErrors): number {
  return Object.values(errors).filter((messages) => messages && messages.length > 0).length
}

function identityOf(saved: DraftSaved): DraftIdentity {
  return { id: saved.id, requestNumber: saved.requestNumber, status: saved.status, version: saved.version }
}

/**
 * Saving and reopening the draft. Each step's values are checked in the browser first (the same rules as the API);
 * the API's answer then decides: field errors land on their fields, a stale version offers a reload, and the draft's
 * id goes into the address so a page reload reopens it. `onLoaded` hears about every loaded draft (e.g. to mark the
 * steps it has completed).
 */
export function useDraftSaving(initialDraftId: number | null, onLoaded?: (view: DraftView) => void): DraftSaving {
  const form = useMedicalRequestForm()
  const { services, draft } = form
  const [loading, setLoading] = useState(initialDraftId !== null)
  const [saving, setSaving] = useState(false)
  const [savedAt, setSavedAt] = useState<Date | null>(null)
  const [reopenedFrom, setReopenedFrom] = useState<string | null>(null)
  const [problem, setProblem] = useState<DraftProblem | null>(null)
  const [loadRequest, setLoadRequest] = useState<{ id: number; attempt: number } | null>(
    initialDraftId === null ? null : { id: initialDraftId, attempt: 0 },
  )

  // The latest form and callback, for the load answer (they change with every render; the request decides a load).
  const latest = useRef({ form, onLoaded })
  useEffect(() => {
    latest.current = { form, onLoaded }
  })

  // Load (or reload) a draft.
  useEffect(() => {
    if (loadRequest === null) {
      return
    }
    const controller = new AbortController()
    services.drafts.get(loadRequest.id, controller.signal).then(
      (view) => {
        latest.current.form.resetValues(valuesFromDraft(view))
        latest.current.form.setSaved(identityOf(view))
        latest.current.form.clinicSchedule.setWarnings(view.scheduleWarnings)
        latest.current.onLoaded?.(view)
        setReopenedFrom(view.reopenedFromNumber)
        setProblem(null)
        setLoading(false)
      },
      (error: unknown) => {
        if (controller.signal.aborted) {
          return
        }
        // The caller's own request was submitted: open its submitted page instead of the editable wizard (section 14.15).
        if (error instanceof ApiProblem && error.conflictCode === 'not-a-draft' && error.submitted) {
          navigate(appPaths.submitted(error.submitted.id), { replace: true })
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

  const showFieldErrors = (errors: FieldErrors) => {
    form.setErrors(errors)
    setProblem({ kind: 'fix-fields', message: t('medicalRequests.create.problems.fixFields', { count: Math.max(countFields(errors), 1) }) })
    // After the errors render, put the keyboard on the first one.
    requestAnimationFrame(() => focusFirstError(errors))
  }

  const save = async (part: FormPart, mode: ServiceCoverageMode): Promise<SaveResult> => {
    const { values, serviceCoverage, lookups, clinicSchedule, reviewAttach } = form
    // The part itself, after the earlier ones with unsaved changes (Step 1 also when there is no draft yet).
    const parts = FORM_PARTS.slice(0, FORM_PARTS.indexOf(part) + 1).filter(
      (p) => p === part || form.dirtyParts[p] || (p === 'requestDetails' && form.draft === null),
    )

    // Check everything in the browser before saving anything.
    for (const p of parts) {
      const clientErrors =
        p === 'requestDetails'
          ? validateRequestDetails(values, form.today)
          : p === 'serviceCoverage'
            ? validateServiceCoverage(values, mode, {
                serviceTypes: lookups.serviceTypes,
                packages: serviceCoverage.packages,
                loadingPackages: serviceCoverage.loadingPackages,
              })
            : p === 'clinicSchedule'
              ? validateClinicSchedule(values, mode, clinicSchedule.warnings)
              : validateReviewAttach(values)
      if (countFields(clientErrors) > 0) {
        showFieldErrors(clientErrors)
        return { saved: false, part: p }
      }
    }

    setSaving(true)
    setProblem(null)
    let identity = form.draft
    let current: FormPart = parts[0]
    try {
      for (const p of parts) {
        current = p
        if (p === 'requestDetails') {
          const input = toDraftInput(values)
          identity = identityOf(identity ? await services.drafts.update(identity.id, input, identity.version) : await services.drafts.create(withRenewal(input, form.renewal)))
        } else if (identity && p === 'serviceCoverage') {
          const input = toServiceCoverageInput(values, lookups.serviceTypes)
          identity = identityOf(await services.drafts.updateServiceCoverage(identity.id, input, mode, identity.version))
        } else if (identity && p === 'clinicSchedule') {
          const saved = await services.drafts.updateClinicSchedule(identity.id, toClinicScheduleInput(values), mode, identity.version)
          clinicSchedule.setWarnings(saved.warnings)
          identity = identityOf(saved)
        } else if (identity) {
          const saved = await services.drafts.updateReview(identity.id, values.remarks.trim() || null, mode, identity.version)
          reviewAttach.setReadiness(saved.readiness)
          identity = identityOf(saved)
        }
        if (identity) {
          form.setSaved(identity, p)
        }
      }
      form.setErrors({})
      setSavedAt(new Date())
      return { saved: true }
    } catch (error) {
      if (!(error instanceof ApiProblem)) {
        setProblem({ kind: 'error', message: t('medicalRequests.create.problems.saveFailed', { message: describeProblem(error) }) })
      } else if (error.kind === 'validation') {
        if (current === 'clinicSchedule') {
          // The time was refused (e.g. someone else took the last place): show the clinic's slots as they are now and
          // clear the time; the API's message stays on the slots.
          if (error.fieldErrors.appointmentStartTime?.length && values.clinic) {
            clinicSchedule.refresh(values.clinic.id)
            form.setValue('appointmentStartTime', '')
          }
          clinicSchedule.setWarnings(error.warnings)
        }
        if (current === 'reviewAttach' && error.readiness) {
          reviewAttach.setReadiness(error.readiness)
        }
        const { [FieldKey.Readiness]: notReady, ...fieldErrors } = error.fieldErrors
        if (countFields(fieldErrors) === 0 && notReady?.length) {
          // Nothing to fix on the screen's fields: the panel lists what to do.
          form.setErrors({})
          setProblem({ kind: 'not-ready', message: t('medicalRequests.create.problems.notReady') })
          return { saved: false, part: current }
        }
        showFieldErrors(fieldErrors)
        return { saved: false, part: current }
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
      return { saved: false, part: null }
    } finally {
      setSaving(false)
    }
  }

  return {
    loading,
    saving,
    savedAt,
    reopenedFrom,
    problem,
    dismissProblem: () => setProblem(null),
    save,
    reload: () => {
      if (draft) {
        form.reviewAttach.reload()
        setLoading(true)
        setLoadRequest((previous) => ({ id: draft.id, attempt: (previous?.attempt ?? 0) + 1 }))
      }
    },
  }
}
