import { t } from '../../../../../i18n/i18n.ts'
import { FieldKey, Limits, type FieldErrors, type PackageOption, type ServiceCoverageMode, type ServiceTypeOption } from '../../../types/medicalRequest.ts'
import { needsOtherText, parseShare, type ServiceCoverageValues } from '../../wizard/formModel.ts'

/** What the rules need besides the values: the service cards and the packages valid for the selection. */
export type ServiceCoverageContext = {
  serviceTypes: readonly ServiceTypeOption[]
  packages: readonly PackageOption[]
  /** While the package list loads, whether the chosen package still matches is left to the API. */
  loadingPackages: boolean
}

/**
 * Step 2's rules, the same as the API's (docs/architecture/medical-request-draft.md, section 11.4), with the same
 * field keys and messages. `draft` (Save as Draft) checks only lengths and the share's range; `advance` (Next) also
 * requires a complete, consistent step. The API checks them again, and its errors land on the same fields.
 */
export function validateServiceCoverage(values: ServiceCoverageValues, mode: ServiceCoverageMode, context: ServiceCoverageContext): FieldErrors {
  const errors: Record<string, string[]> = {}
  const add = (key: string, message: string) => {
    ;(errors[key] ??= []).push(message)
  }
  const advance = mode === 'advance'
  const message = (key: string, options?: Record<string, unknown>) => t(`medicalRequests.create.serviceCoverage.validation.${key}`, options)

  if (advance && values.serviceTypeIds.length === 0) {
    add(FieldKey.ServiceTypeIds, message('chooseService'))
  }

  if (needsOtherText(values.serviceTypeIds, context.serviceTypes)) {
    const otherText = values.otherServiceText.trim()
    if (otherText.length > Limits.OtherServiceText) {
      add(FieldKey.OtherServiceText, t('medicalRequests.create.validation.tooLong', { max: Limits.OtherServiceText }))
    } else if (advance && otherText.length === 0) {
      add(FieldKey.OtherServiceText, message('describeOther'))
    }
  }

  if (advance && !context.loadingPackages) {
    if (values.package === null && context.packages.length > 0) {
      // A package is required only when one exists for these services (section 11.10, question 2).
      add(FieldKey.PackageId, message('choosePackage'))
    } else if (values.package !== null && !context.packages.some((p) => p.id === values.package?.id)) {
      add(FieldKey.PackageId, message('packageMismatch'))
    }
  }

  if (advance && values.coverageType === null) {
    add(FieldKey.CoverageType, message('chooseCoverage'))
  }

  if (values.coverageType === 'PartiallyCovered') {
    const typed = values.companySharePercent.trim()
    const share = parseShare(typed)
    if (typed.length > 0 && (share === null || share < Limits.MinCompanySharePercent || share > Limits.MaxCompanySharePercent)) {
      add(FieldKey.CompanySharePercent, message('shareRange'))
    } else if (advance && typed.length === 0) {
      add(FieldKey.CompanySharePercent, message('enterShare'))
    }
  }

  return errors
}
