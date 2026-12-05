import { createContext, useContext } from 'react'
import type { MedicalRequestServices } from '../../services/index.ts'
import type { FieldErrors } from '../../types/medicalRequest.ts'
import type { DraftIdentity, RequestDetailsValues } from './formModel.ts'

/**
 * Everything the wizard's steps and panels share: the values being edited, field errors (from the form's own checks
 * or the API's 400), the saved draft, and the services to call. Provided by MedicalRequestFormProvider.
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
