import { Construction } from 'lucide-react'
import { t } from '../../../../i18n/i18n.ts'
import { StepSection } from './StepSection.tsx'

type StepPlaceholderProps = {
  title: string
  description: string
}

/** A step that is planned but not built yet (Steps 2–5). */
export function StepPlaceholder({ title, description }: StepPlaceholderProps) {
  return (
    <StepSection title={title} description={description}>
      <div className="wizard-step__placeholder">
        <Construction size={28} aria-hidden="true" />
        <p>{t('medicalRequests.create.placeholder.notBuilt')}</p>
      </div>
    </StepSection>
  )
}
