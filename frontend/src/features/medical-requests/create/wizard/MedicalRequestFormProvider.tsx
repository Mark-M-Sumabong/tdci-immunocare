import { useEffect, useMemo, useState, type ReactNode } from 'react'
import { apiServices, type MedicalRequestServices } from '../../services/index.ts'
import { describeProblem } from '../../services/http.ts'
import type { DeploymentOption, FieldErrors, LookupOption, ServiceTypeOption } from '../../types/medicalRequest.ts'
import { localToday } from '../steps/RequestDetailsStep/requestDetailsSchema.ts'
import {
  ALSO_SAVES,
  EMPTY_VALUES,
  FORM_PARTS,
  PART_OF,
  SCHEDULE_KEYS,
  errorKeyOf,
  type DraftIdentity,
  type FormPart,
  type MedicalRequestValues,
} from './formModel.ts'
import { MedicalRequestFormContext, type FormLookups, type MedicalRequestForm, type Prefilled, type Renewal } from './MedicalRequestFormContext.ts'
import { useClinicScheduleData } from './useClinicScheduleData.ts'
import { useReviewAttachData } from './useReviewAttachData.ts'
import { useServiceCoverageData } from './useServiceCoverageData.ts'
import { useSubmissionData } from './useSubmissionData.ts'

type MedicalRequestFormProviderProps = {
  children: ReactNode
  /** Defaults to the real API; tests and previews pass mockServices(). */
  services?: MedicalRequestServices
}

type Lists = { purposes: LookupOption[]; requestingUnits: LookupOption[]; serviceTypes: ServiceTypeOption[]; error: string | null }

/** Deployments as loaded for one crew member; shown only while that crew member is still the chosen one. */
type LoadedDeployments = { crewMemberId: number; items: DeploymentOption[]; error: string | null }

const CLEAN: Record<FormPart, boolean> = { requestDetails: false, serviceCoverage: false, clinicSchedule: false, reviewAttach: false }

/** Holds the Create Medical Request form for the whole wizard, so values survive moving between steps. */
export function MedicalRequestFormProvider({ children, services = apiServices }: MedicalRequestFormProviderProps) {
  const [values, setValues] = useState<MedicalRequestValues>(EMPTY_VALUES)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [dirtyParts, setDirtyParts] = useState<Record<FormPart, boolean>>(CLEAN)
  const [draft, setDraft] = useState<DraftIdentity | null>(null)
  const [prefilled, setPrefilled] = useState<Prefilled>({ services: false, coverage: false })
  const [renewal, setRenewal] = useState<Renewal | null>(null)
  const [lists, setLists] = useState<Lists>({ purposes: [], requestingUnits: [], serviceTypes: [], error: null })
  const [deployments, setDeployments] = useState<LoadedDeployments | null>(null)
  const [today] = useState(localToday)

  // Purposes, requesting units and service types, once.
  useEffect(() => {
    const controller = new AbortController()
    Promise.all([
      services.lookups.purposes(controller.signal),
      services.lookups.requestingUnits(controller.signal),
      services.lookups.serviceTypes(controller.signal),
    ]).then(
      ([purposes, requestingUnits, serviceTypes]) => setLists({ purposes, requestingUnits, serviceTypes, error: null }),
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setLists((current) => ({ ...current, error: describeProblem(error) }))
        }
      },
    )
    return () => controller.abort()
  }, [services])

  // The chosen crew member's deployments, each time the crew member changes.
  const crewMemberId = values.crewMember?.id ?? null
  useEffect(() => {
    if (crewMemberId === null) {
      return
    }
    const controller = new AbortController()
    services.lookups.deployments(crewMemberId, controller.signal).then(
      (items) => setDeployments({ crewMemberId, items, error: null }),
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setDeployments({ crewMemberId, items: [], error: describeProblem(error) })
        }
      },
    )
    return () => controller.abort()
  }, [services, crewMemberId])

  const clinicSchedule = useClinicScheduleData(services, draft?.id ?? null)
  const reviewAttach = useReviewAttachData(services, draft)
  // A "not ready" refusal can come from files changed elsewhere (another tab): show its readiness at once, and load
  // the files and required documents again so Step 4 shows what the server has, not the list loaded earlier.
  const submission = useSubmissionData(services, draft, (readiness) => {
    reviewAttach.setReadiness(readiness)
    reviewAttach.reload()
    reviewAttach.recheck()
  })

  const setValue = <K extends keyof MedicalRequestValues>(key: K, value: MedicalRequestValues[K]) => {
    // A different clinic, date or time is a different schedule: its acknowledgement and warnings don't carry over.
    const scheduleChanged = (SCHEDULE_KEYS as readonly string[]).includes(key)
    setValues((previous) => ({ ...previous, [key]: value, ...(scheduleChanged ? { scheduleWarningsAcknowledged: false } : {}) }))
    setDirtyParts((previous) => (previous[PART_OF[key]] ? previous : { ...previous, [PART_OF[key]]: true }))
    // A changed field's old error no longer applies.
    const errorKey = errorKeyOf(key)
    setErrors((previous) => (previous[errorKey] ? { ...previous, [errorKey]: undefined } : previous))
    if (scheduleChanged) {
      clinicSchedule.setWarnings([])
    }
  }

  const serviceCoverage = useServiceCoverageData(services, values, () => setValue('package', null))

  const current = deployments !== null && deployments.crewMemberId === crewMemberId ? deployments : null
  const lookups = useMemo<FormLookups>(
    () => ({
      purposes: lists.purposes,
      requestingUnits: lists.requestingUnits,
      deployments: current?.items ?? [],
      loadingDeployments: crewMemberId !== null && current === null,
      serviceTypes: lists.serviceTypes,
      error: lists.error ?? current?.error ?? null,
    }),
    [lists, current, crewMemberId],
  )

  const form: MedicalRequestForm = {
    values,
    setValue,
    resetValues: (next) => {
      setValues(next)
      setErrors({})
      setDirtyParts(CLEAN)
      // A loaded draft's own Step 2 choices are never replaced by the prefill.
      setPrefilled({ services: next.serviceTypeIds.length > 0, coverage: next.coverageType !== null })
    },
    errors,
    setErrors,
    dirty: FORM_PARTS.some((part) => dirtyParts[part]),
    dirtyParts,
    draft,
    setSaved: (saved, part) => {
      setDraft(saved)
      setDirtyParts((previous) => {
        if (!part) {
          return CLEAN
        }
        const next = { ...previous, [part]: false }
        for (const other of ALSO_SAVES[part] ?? []) {
          next[other] = false
        }
        return next
      })
    },
    lookups,
    serviceCoverage,
    clinicSchedule,
    reviewAttach,
    submission,
    renewal,
    setRenewal,
    prefilled,
    markPrefilled: (kind) => setPrefilled((previous) => ({ ...previous, [kind]: true })),
    today,
    services,
  }

  return <MedicalRequestFormContext.Provider value={form}>{children}</MedicalRequestFormContext.Provider>
}
