import { Building2, Handshake, Info, Wallet, type LucideIcon } from 'lucide-react'
import { SelectableCardGroup } from '../../../../../../components/form/SelectableCardGroup.tsx'
import { TextField } from '../../../../../../components/form/TextField.tsx'
import type { RadioOption } from '../../../../../../components/form/radioGroup.ts'
import { t } from '../../../../../../i18n/i18n.ts'
import { COVERAGE_TYPES, FieldKey, Limits, type CoverageType } from '../../../../types/medicalRequest.ts'
import { firstError, parseShare } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../../RequestDetailsStep/requestDetailsSchema.ts'

const ICONS: Record<CoverageType, LucideIcon> = {
  CompanyCovered: Building2,
  PartiallyCovered: Handshake,
  SelfPay: Wallet,
}

/**
 * "Coverage & Entitlement": one of three cards, preselected from the client's policy. While the choice equals the
 * policy default it says "Based on company policy"; otherwise "Changed from policy default". Partially Covered asks
 * for the company's share (1–99%), and shows the crew's share as the rest.
 */
export function CoverageField() {
  const { values, setValue, errors, serviceCoverage } = useMedicalRequestForm()
  const policy = serviceCoverage.coverageDefault
  const options: RadioOption<CoverageType>[] = COVERAGE_TYPES.map((type) => {
    const Icon = ICONS[type]
    return {
      value: type,
      label: t(`medicalRequests.create.serviceCoverage.coverage.${type}.label`),
      description: t(`medicalRequests.create.serviceCoverage.coverage.${type}.description`),
      icon: <Icon size={18} />,
    }
  })

  const share = parseShare(values.companySharePercent)
  const policyType = policy?.coverageType ?? null
  const matchesPolicy =
    policyType !== null &&
    values.coverageType === policyType &&
    (policyType !== 'PartiallyCovered' || share === policy?.companySharePercent)
  const policyHint =
    policyType === null || values.coverageType === null ? undefined : matchesPolicy ? (
      <span className="service-coverage__policy">
        <Info size={14} aria-hidden="true" />
        {t('medicalRequests.create.serviceCoverage.coverage.basedOnPolicy')}
      </span>
    ) : (
      <span className="service-coverage__policy service-coverage__policy--changed">
        <Info size={14} aria-hidden="true" />
        {t('medicalRequests.create.serviceCoverage.coverage.changedFromPolicy', {
          policy: t(`medicalRequests.create.serviceCoverage.coverage.${policyType}.label`),
        })}
      </span>
    )
  const validShare = share !== null && share >= Limits.MinCompanySharePercent && share <= Limits.MaxCompanySharePercent

  return (
    <>
      <SelectableCardGroup
        name={fieldControlId(FieldKey.CoverageType)}
        label={t('medicalRequests.create.serviceCoverage.coverage.label')}
        options={options}
        value={values.coverageType}
        onChange={(type) => setValue('coverageType', type)}
        columns={3}
        required
        requiredText={t('medicalRequests.create.details.requiredText')}
        hint={policyHint}
        error={firstError(errors, FieldKey.CoverageType)}
      />
      {values.coverageType === 'PartiallyCovered' ? (
        <div className="service-coverage__share">
          <TextField
            id={fieldControlId(FieldKey.CompanySharePercent)}
            label={t('medicalRequests.create.serviceCoverage.coverage.share.label')}
            value={values.companySharePercent}
            onChange={(text) => setValue('companySharePercent', text)}
            maxLength={2}
            required
            requiredText={t('medicalRequests.create.details.requiredText')}
            hint={
              validShare
                ? t('medicalRequests.create.serviceCoverage.coverage.share.split', { company: share, crew: 100 - share })
                : t('medicalRequests.create.serviceCoverage.coverage.share.hint')
            }
            error={firstError(errors, FieldKey.CompanySharePercent)}
          />
        </div>
      ) : null}
    </>
  )
}
