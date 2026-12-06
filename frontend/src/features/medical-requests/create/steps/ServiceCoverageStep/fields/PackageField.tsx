import { Info, X } from 'lucide-react'
import { SelectField } from '../../../../../../components/form/SelectField.tsx'
import { t } from '../../../../../../i18n/i18n.ts'
import { FieldKey } from '../../../../types/medicalRequest.ts'
import { firstError } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../../RequestDetailsStep/requestDetailsSchema.ts'

/**
 * "Select Procedure / Package": only the packages valid for the selected services and the purpose. It is required
 * only when at least one exists (section 11.10, question 2). When a change of services clears the chosen package, a
 * notice says so.
 */
export function PackageField() {
  const { values, setValue, errors, serviceCoverage } = useMedicalRequestForm()
  const { packages, loadingPackages, packagesError, packageNotice, dismissPackageNotice } = serviceCoverage
  const noServices = values.serviceTypeIds.length === 0
  const options = packages.map((p) => ({ value: String(p.id), label: p.name }))
  // Keep the chosen package shown while its list (re)loads.
  if (values.package && !options.some((o) => o.value === String(values.package?.id))) {
    options.unshift({ value: String(values.package.id), label: values.package.name })
  }
  const placeholder = noServices
    ? t('medicalRequests.create.serviceCoverage.package.chooseServicesFirst')
    : loadingPackages
      ? t('medicalRequests.create.serviceCoverage.package.loading')
      : packages.length === 0
        ? t('medicalRequests.create.serviceCoverage.package.none')
        : t('medicalRequests.create.serviceCoverage.package.placeholder')

  return (
    <div className="service-coverage__package">
      <SelectField
        id={fieldControlId(FieldKey.PackageId)}
        label={t('medicalRequests.create.serviceCoverage.package.label')}
        placeholder={placeholder}
        options={options}
        value={values.package ? String(values.package.id) : ''}
        onChange={(value) => {
          const chosen = packages.find((p) => String(p.id) === value)
          setValue('package', chosen ? { id: chosen.id, name: chosen.name } : null)
          dismissPackageNotice()
        }}
        disabled={options.length === 0}
        required={packages.length > 0}
        requiredText={t('medicalRequests.create.details.requiredText')}
        hint={packagesError ? t('medicalRequests.create.serviceCoverage.package.failed', { message: packagesError }) : undefined}
        error={firstError(errors, FieldKey.PackageId)}
      />
      {packageNotice ? (
        <p className="service-coverage__notice" role="status">
          <Info size={16} aria-hidden="true" />
          <span>{packageNotice}</span>
          <button
            type="button"
            className="service-coverage__notice-close"
            aria-label={t('medicalRequests.create.serviceCoverage.package.dismiss')}
            onClick={dismissPackageNotice}
          >
            <X size={14} aria-hidden="true" />
          </button>
        </p>
      ) : null}
    </div>
  )
}
