import { SectionFailed as SharedSectionFailed } from '../../../../../../components/feedback/SectionFailed.tsx'
import { ptText } from '../processTrackingText.ts'

/** A section the server couldn't build, with this tab's text (components/feedback/SectionFailed). */
export function SectionFailed() {
  return <SharedSectionFailed message={ptText('sectionFailed')} />
}
