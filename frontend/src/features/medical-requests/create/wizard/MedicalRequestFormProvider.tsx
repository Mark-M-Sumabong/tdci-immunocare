import { useEffect, useMemo, useState, type ReactNode } from 'react'
import { apiServices, type MedicalRequestServices } from '../../services/index.ts'
import { describeProblem } from '../../services/http.ts'
import type { DeploymentOption, FieldErrors, LookupOption } from '../../types/medicalRequest.ts'
import { localToday } from '../steps/RequestDetailsStep/requestDetailsSchema.ts'
import { EMPTY_REQUEST_DETAILS, type DraftIdentity, type RequestDetailsValues } from './formModel.ts'
import { MedicalRequestFormContext, type FormLookups, type MedicalRequestForm } from './MedicalRequestFormContext.ts'

type MedicalRequestFormProviderProps = {
  children: ReactNode
  /** Defaults to the real API; tests and previews pass mockServices(). */
  services?: MedicalRequestServices
}

type Lists = { purposes: LookupOption[]; requestingUnits: LookupOption[]; error: string | null }

/** Deployments as loaded for one crew member; shown only while that crew member is still the chosen one. */
type LoadedDeployments = { crewMemberId: number; items: DeploymentOption[]; error: string | null }

/** Holds the Create Medical Request form for the whole wizard, so values survive moving between steps. */
export function MedicalRequestFormProvider({ children, services = apiServices }: MedicalRequestFormProviderProps) {
  const [values, setValues] = useState<RequestDetailsValues>(EMPTY_REQUEST_DETAILS)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [dirty, setDirty] = useState(false)
  const [draft, setDraft] = useState<DraftIdentity | null>(null)
  const [lists, setLists] = useState<Lists>({ purposes: [], requestingUnits: [], error: null })
  const [deployments, setDeployments] = useState<LoadedDeployments | null>(null)
  const [today] = useState(localToday)

  // Purposes and requesting units, once.
  useEffect(() => {
    const controller = new AbortController()
    Promise.all([services.lookups.purposes(controller.signal), services.lookups.requestingUnits(controller.signal)]).then(
      ([purposes, requestingUnits]) => setLists({ purposes, requestingUnits, error: null }),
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

  const current = deployments !== null && deployments.crewMemberId === crewMemberId ? deployments : null
  const lookups = useMemo<FormLookups>(
    () => ({
      purposes: lists.purposes,
      requestingUnits: lists.requestingUnits,
      deployments: current?.items ?? [],
      loadingDeployments: crewMemberId !== null && current === null,
      error: lists.error ?? current?.error ?? null,
    }),
    [lists, current, crewMemberId],
  )

  const form = useMemo<MedicalRequestForm>(
    () => ({
      values,
      setValue: (key, value) => {
        setValues((previous) => ({ ...previous, [key]: value }))
        setDirty(true)
        // A changed field's old error no longer applies.
        setErrors((previous) => (previous[key] ? { ...previous, [key]: undefined } : previous))
      },
      resetValues: (next) => {
        setValues(next)
        setErrors({})
        setDirty(false)
      },
      errors,
      setErrors,
      dirty,
      draft,
      setSaved: (saved) => {
        setDraft(saved)
        setDirty(false)
      },
      lookups,
      today,
      services,
    }),
    [values, errors, dirty, draft, lookups, today, services],
  )

  return <MedicalRequestFormContext.Provider value={form}>{children}</MedicalRequestFormContext.Provider>
}
