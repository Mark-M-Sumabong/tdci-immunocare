import { useMemo, useState, type ReactNode } from 'react'
import { apiServices, type MedicalRequestServices } from '../../services/index.ts'
import type { FieldErrors } from '../../types/medicalRequest.ts'
import { EMPTY_REQUEST_DETAILS, type DraftIdentity, type RequestDetailsValues } from './formModel.ts'
import { MedicalRequestFormContext, type MedicalRequestForm } from './MedicalRequestFormContext.ts'

type MedicalRequestFormProviderProps = {
  children: ReactNode
  /** Defaults to the real API; tests and previews pass mockServices(). */
  services?: MedicalRequestServices
}

/** Holds the Create Medical Request form for the whole wizard, so values survive moving between steps. */
export function MedicalRequestFormProvider({ children, services = apiServices }: MedicalRequestFormProviderProps) {
  const [values, setValues] = useState<RequestDetailsValues>(EMPTY_REQUEST_DETAILS)
  const [errors, setErrors] = useState<FieldErrors>({})
  const [dirty, setDirty] = useState(false)
  const [draft, setDraft] = useState<DraftIdentity | null>(null)

  const form = useMemo<MedicalRequestForm>(
    () => ({
      values,
      setValue: (key, value) => {
        setValues((current) => ({ ...current, [key]: value }))
        setDirty(true)
        // A changed field's old error no longer applies.
        setErrors((current) => (current[key] ? { ...current, [key]: undefined } : current))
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
      services,
    }),
    [values, errors, dirty, draft, services],
  )

  return <MedicalRequestFormContext.Provider value={form}>{children}</MedicalRequestFormContext.Provider>
}
