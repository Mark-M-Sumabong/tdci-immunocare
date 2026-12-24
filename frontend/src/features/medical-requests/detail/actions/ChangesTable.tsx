import { fieldText } from './edit/editForm.ts'
import { at } from './actionText.ts'
import type { ChangedField } from './types.ts'

type ChangesTableProps = {
  changes: readonly ChangedField[]
  caption: string
  /** Fields that need approval, marked beside their name. */
  material?: readonly string[]
}

/** What changes, before and after. Before is left out for a change that never replaced anything. */
export function ChangesTable({ changes, caption, material = [] }: ChangesTableProps) {
  const before = changes.some((change) => change.before !== null)
  const text = (change: ChangedField, value: ChangedField['after'] | null) => fieldText(change.field, value) ?? at('edit.empty')
  return (
    <div className="changes-table__scroll">
      <table className="changes-table">
        <caption className="visually-hidden">{caption}</caption>
        <thead>
          <tr>
            <th scope="col">{at('changes.field')}</th>
            {before ? <th scope="col">{at('changes.before')}</th> : null}
            <th scope="col">{at('changes.after')}</th>
          </tr>
        </thead>
        <tbody>
          {changes.map((change) => (
            <tr key={change.field}>
              <th scope="row">
                {at(`edit.fields.${change.field}`)}
                {material.includes(change.field) ? <span className="changes-table__note">{at('edit.needsApproval')}</span> : null}
              </th>
              {before ? <td>{text(change, change.before)}</td> : null}
              <td className="changes-table__after">{text(change, change.after)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
