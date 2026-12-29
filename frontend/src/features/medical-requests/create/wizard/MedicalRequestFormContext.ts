import { createContext, useContext } from 'react'
import type { MedicalRequestServices } from '../../services/index.ts'
import type {
  CoverageDefault,
  DeploymentOption,
  FieldErrors,
  LookupOption,
  PackageOption,
  ServiceTypeOption,
} from '../../types/medicalRequest.ts'
import type { DraftIdentity, FormPart, MedicalRequestValues } from './formModel.ts'
import type { ClinicScheduleData } from './useClinicScheduleData.ts'
import type { ReviewAttachData } from './useReviewAttachData.ts'
import type { SubmissionData } from './useSubmissionData.ts'

/**
 * The lists the form chooses from. Purposes, units and service types load once; deployments load for the chosen
 * crew member.
 */
export type FormLookups = {
  purposes: LookupOption[]
  requestingUnits: LookupOption[]
  /** The chosen crew member's Planned and Onboard deployments (empty without a crew member). */
  deployments: DeploymentOption[]
  loadingDeployments: boolean
  /** Step 2's service cards. */
  serviceTypes: ServiceTypeOption[]
  /** Why a list couldn't be loaded, or null. */
  error: string | null
}

/** Step 2's data that follows the form's values. */
export type ServiceCoverageData = {
  /** The packages valid for the selected services and the purpose (empty without services). */
  packages: PackageOption[]
  loadingPackages: boolean
  packagesError: string | null
  /** Set when a chosen package stopped matching the services and was cleared. */
  packageNotice: string | null
  dismissPackageNotice: () => void
  /** Clears the package because the services changed (with the notice). */
  clearPackage: () => void
  /** The client's coverage policy for the crew member and purpose; null while loading, unknown or failed. */
  coverageDefault: CoverageDefault | null
}

/** What has been prefilled on Step 2 already, so a choice the user cleared is not filled in again. */
export type Prefilled = { services: boolean; coverage: boolean }

/**
 * Everything the wizard's steps and panels share: the values being edited, field errors (from the form's own checks
 * or the API's 400), the saved draft, the lists to choose from and the services to call. Provided by
 * MedicalRequestFormProvider.
 */
export type Renewal = { crewId: number; recordId: number }

export type MedicalRequestForm = {
  values: MedicalRequestValues
  setValue: <K extends keyof MedicalRequestValues>(key: K, value: MedicalRequestValues[K]) => void
  /** Replaces every value at once, e.g. when a draft is loaded. Clears errors and marks the form unchanged. */
  resetValues: (values: MedicalRequestValues) => void
  errors: FieldErrors
  setErrors: (errors: FieldErrors) => void
  /** True once any value changed since the form was loaded or last saved. */
  dirty: boolean
  /** Which parts have unsaved changes (each is saved by its own step). */
  dirtyParts: Record<FormPart, boolean>
  draft: DraftIdentity | null
  /** Records a successful save of one part (or, without a part, a loaded draft) and marks it unchanged. */
  setSaved: (draft: DraftIdentity, part?: FormPart) => void
  lookups: FormLookups
  serviceCoverage: ServiceCoverageData
  /** Step 3's warnings, search, calendar and its cache. */
  clinicSchedule: ClinicScheduleData
  /** Step 4's files, required documents and readiness (loaded once Step 4 opens). */
  reviewAttach: ReviewAttachData
  /** Step 5's attestation and submission. */
  submission: SubmissionData
  /** The medical record this request renews (Request Renewal), sent with the first save; null normally. */
  renewal: Renewal | null
  setRenewal: (renewal: Renewal | null) => void
  prefilled: Prefilled
  markPrefilled: (kind: keyof Prefilled) => void
  /** Today in the browser's time zone ("yyyy-MM-dd"): the earliest target date. */
  today: string
  services: MedicalRequestServices
}

export const MedicalRequestFormContext = createContext<MedicalRequestForm | null>(null)

/** The wizard's shared form. Only for components inside MedicalRequestFormProvider. */
export function useMedicalRequestForm(): MedicalRequestForm {
  const form = useContext(MedicalRequestFormContext)
  if (!form) {
    throw new Error('useMedicalRequestForm must be used inside MedicalRequestFormProvider.')
  }
  return form
}
