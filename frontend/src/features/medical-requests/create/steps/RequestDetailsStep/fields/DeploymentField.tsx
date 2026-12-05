import { SelectField } from '../../../../../../components/form/SelectField.tsx'
import { t } from '../../../../../../i18n/i18n.ts'
import { FieldKey } from '../../../../types/medicalRequest.ts'
import { formatDeployment } from '../../../format.ts'
import { firstError } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../requestDetailsSchema.ts'

/** Assignment / Vessel (optional): the chosen crew member's planned or current deployments. */
export function DeploymentField() {
  const { values, setValue, errors, lookups } = useMedicalRequestForm()
  const hasCrew = values.crewMember !== null
  const hint = !hasCrew
    ? t('medicalRequests.create.details.deployment.chooseCrewFirst')
    : !lookups.loadingDeployments && lookups.deployments.length === 0
      ? t('medicalRequests.create.details.deployment.none')
      : t('medicalRequests.create.details.deployment.hint')

  return (
    <SelectField
      id={fieldControlId(FieldKey.DeploymentId)}
      label={t('medicalRequests.create.details.deployment.label')}
      placeholder={t('medicalRequests.create.details.deployment.placeholder')}
      options={lookups.deployments.map((deployment) => ({ value: String(deployment.id), label: formatDeployment(deployment) }))}
      value={values.deploymentId === null ? '' : String(values.deploymentId)}
      onChange={(value) => setValue('deploymentId', value === '' ? null : Number(value))}
      disabled={!hasCrew || lookups.loadingDeployments}
      hint={hint}
      error={firstError(errors, FieldKey.DeploymentId)}
    />
  )
}
