import { costText } from '../costText.ts'

/** A section the server couldn't build: it says so, and the other sections still show. */
export function SectionFailed() {
  return (
    <p className="request-overview__error" role="alert">
      {costText('sectionFailed')}
    </p>
  )
}
