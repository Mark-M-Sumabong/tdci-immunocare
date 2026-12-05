import { Sparkles } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'

/**
 * "AI Assist – ImmunoCare": recommendations for the chosen crew member and purpose (TODO(recommendations): fixed
 * rules per purpose for now). Module 5 shows the empty state; Module 6 loads the recommendations.
 */
export function AiAssistPanel() {
  return (
    <Panel title="AI Assist – ImmunoCare" icon={<Sparkles size={16} aria-hidden="true" />} className="ai-assist">
      <p className="ai-assist__empty">Choose a crew member and a purpose to see recommendations.</p>
    </Panel>
  )
}
