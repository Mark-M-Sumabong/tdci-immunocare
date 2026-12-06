import type { MedicalRequestForm } from '../../wizard/MedicalRequestFormContext.ts'

/**
 * Fills in Step 2 when the user moves on to it, once per draft (section 11.2): the service with the same code as the
 * Step 1 purpose (PEME → PEME), and the coverage from the client's policy for the crew member and purpose. Only
 * empty choices are filled, and never again after the user has seen them, so a choice the user cleared stays
 * cleared. A missing policy (or a failed lookup) simply leaves the coverage empty.
 */
export async function prefillServiceCoverage(form: MedicalRequestForm): Promise<void> {
  const { values, lookups, prefilled, setValue, markPrefilled, services } = form

  if (!prefilled.services && lookups.serviceTypes.length > 0) {
    const purposeCode = lookups.purposes.find((p) => p.id === values.purposeId)?.code
    const service = lookups.serviceTypes.find((s) => s.code === purposeCode)
    if (values.serviceTypeIds.length === 0 && service) {
      setValue('serviceTypeIds', [service.id])
    }
    markPrefilled('services')
  }

  const crewMemberId = values.crewMember?.id
  if (!prefilled.coverage && crewMemberId !== undefined && values.purposeId !== null) {
    if (values.coverageType === null) {
      try {
        const policy = await services.lookups.coverageDefault(crewMemberId, values.purposeId)
        if (policy.coverageType !== null) {
          setValue('coverageType', policy.coverageType)
          if (policy.companySharePercent !== null) {
            setValue('companySharePercent', String(policy.companySharePercent))
          }
        }
      } catch {
        // No preselection; the user chooses.
      }
    }
    markPrefilled('coverage')
  }
}
