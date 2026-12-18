import { ptText } from '../processTrackingText.ts'

/** A section the server couldn't build: it says so, and the other sections still show. */
export function SectionFailed() {
  return (
    <p className="request-overview__error" role="alert">
      {ptText('sectionFailed')}
    </p>
  )
}
