import { Construction } from 'lucide-react'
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
        <p>This step has not been built yet.</p>
      </div>
    </StepSection>
  )
}
