import { SectionFailed as SharedSectionFailed } from '../../../../../../components/feedback/SectionFailed.tsx'
import { costText } from '../costText.ts'

/** A section the server couldn't build, with this tab's text (components/feedback/SectionFailed). */
export function SectionFailed() {
  return <SharedSectionFailed message={costText('sectionFailed')} />
}
