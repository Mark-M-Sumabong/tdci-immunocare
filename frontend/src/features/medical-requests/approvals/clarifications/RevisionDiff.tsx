import '../../detail/actions/actions.css'
import { at } from '../../detail/actions/actionText.ts'
import type { Revision } from '../types.ts'
import { clt, documentChange, revisionRows } from './clarificationText.ts'

/** What changed between the question and the answer: fields before and after, and documents. */
export function RevisionDiff({ changes }: { changes: Revision | null }) {
  if (!changes) {
    return <p className="hub__muted hub__note">{clt('revision.none')}</p>
  }
  const rows = revisionRows(changes)
  return (
    <>
      {rows.length > 0 ? (
        <div className="changes-table__scroll">
          <table className="changes-table">
            <caption className="visually-hidden">{clt('revision.caption')}</caption>
            <thead>
              <tr>
                <th scope="col">{at('changes.field')}</th>
                <th scope="col">{clt('revision.before')}</th>
                <th scope="col">{clt('revision.after')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => (
                <tr key={row.field}>
                  <th scope="row">{at(`edit.fields.${row.field}`)}</th>
                  <td>{row.before ?? at('edit.empty')}</td>
                  <td className="changes-table__after">{row.after ?? at('edit.empty')}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : null}
      {changes.documents.length > 0 ? (
        <ul className="clarification-documents" aria-label={clt('revision.documents')}>
          {changes.documents.map((document, index) => (
            <li key={index}>{documentChange(document)}</li>
          ))}
        </ul>
      ) : null}
    </>
  )
}
