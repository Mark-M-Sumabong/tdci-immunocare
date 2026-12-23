/**
 * A section the server couldn't build: it says so, and the other sections still show. Each tab passes its own text
 * (the Documents tab's asks for a reload; the others say the rest of the tab is shown).
 */
export function SectionFailed({ message }: { message: string }) {
  return (
    <p className="request-overview__error" role="alert">
      {message}
    </p>
  )
}
