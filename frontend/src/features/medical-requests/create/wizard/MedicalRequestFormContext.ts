import { createContext, useContext } from 'react'
import type { MedicalRequestServices } from '../../services/index.ts'
import type { DeploymentOption, FieldErrors, LookupOption } from '../../types/medicalRequest.ts'
import type { DraftIdentity, RequestDetailsValues } from './formModel.ts'

/** The lists Step 1 chooses from. Purposes and units load once; deployments load for the chosen crew member. */
export type FormLookups = {
  purposes: LookupOption[]
  requestingUnits: LookupOption[]
  /** The chosen crew member's Planned and Onboard deployments (empty without a crew member). */
  deployments: DeploymentOption[]
  loadingDeployments: boolean
  /** Why a list couldn't be loaded, or null. */
  error: string | null
}

/**
 * Everything the wizard's steps and panels share: the values being edited, field errors (from the form's own checks
 * or the API's 400), the saved draft, the lists to choose from and the services to call. Provided by
 * MedicalRequestFormProvider.
 */
export type MedicalRequestForm = {
  values: RequestDetailsValues
  setValue: <K extends keyof RequestDetailsValues>(key: K, value: RequestDetailsValues[K]) => void
  /** Replaces every value at once, e.g. when a draft is loaded. Clears errors and marks the form unchanged. */
  resetValues: (values: RequestDetailsValues) => void
  errors: FieldErrors
  setErrors: (errors: FieldErrors) => void
  /** True once any value changed since the form was loaded or last saved. */
  dirty: boolean
  draft: DraftIdentity | null
  /** Records a successful save (or a loaded draft) and marks the form unchanged. */
  setSaved: (draft: DraftIdentity) => void
  lookups: FormLookups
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
