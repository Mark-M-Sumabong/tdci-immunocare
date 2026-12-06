import { t } from '../../../../../i18n/i18n.ts'
import { StepSection } from '../StepSection.tsx'
import { CoverageField } from './fields/CoverageField.tsx'
import { PackageField } from './fields/PackageField.tsx'
import { ServiceTypesField } from './fields/ServiceTypesField.tsx'
import { PackageInclusionsPanel } from './PackageInclusionsPanel.tsx'
import './ServiceCoverageStep.css'

/**
 * Step 2: the medical services requested, the procedure or package, and what the company covers. Each field reads
 * and writes the shared form and shows its own error, whether the browser's check or the API's found it. The
 * services and the coverage are prefilled when the user arrives from Step 1 (prefillServiceCoverage).
 */
export function ServiceCoverageStep() {
  return (
    <StepSection title={t('medicalRequests.create.serviceCoverage.title')} description={t('medicalRequests.create.serviceCoverage.description')}>
      <div className="service-coverage">
        <ServiceTypesField />
        <PackageField />
        <CoverageField />
        <PackageInclusionsPanel />
      </div>
    </StepSection>
  )
}
