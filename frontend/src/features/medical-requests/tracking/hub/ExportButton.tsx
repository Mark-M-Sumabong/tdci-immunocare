import { Download } from 'lucide-react'
import { useState } from 'react'
import { Panel } from '../../../../components/Panel.tsx'
import { formatCount } from '../../../../utils/format.ts'
import { ht } from './hubText.ts'

export type ExportChoice = 'filtered' | 'selected'

/** What an export is doing, shown beside its button. */
export type ExportState = { kind: 'idle' } | { kind: 'running' } | { kind: 'done'; fileName: string } | { kind: 'failed'; message: string }

type ExportProps = {
  /** How many requests match the filters; null when the page doesn't know (By Crew and By Clinic count groups). */
  total: number | null
  selected: number
  state: ExportState
  onExport: (choice: ExportChoice) => void
}

/** The footer's button: the selected rows when there are any, otherwise the whole filtered list. */
export function ExportButton({ total, selected, state, onExport }: ExportProps) {
  const running = state.kind === 'running'
  return (
    <button
      type="button"
      className="button"
      disabled={running || (total === 0 && selected === 0)}
      onClick={() => onExport(selected > 0 ? 'selected' : 'filtered')}
    >
      <Download size={16} aria-hidden="true" />
      {running ? ht('export.running') : selected > 0 ? ht('export.buttonSelected', { count: selected }) : ht('export.buttonAll')}
    </button>
  )
}

export function ExportMessage({ state }: { state: ExportState }) {
  return (
    <div role="status">
      {state.kind === 'done' ? <p className="hub__note">{ht('export.done', { name: state.fileName })}</p> : null}
      {state.kind === 'failed' ? <p className="hub__problem">{ht('export.failed', { message: state.message })}</p> : null}
    </div>
  )
}

/** Reports & Export: the same button with its choices and what the file holds written out. */
export function ExportPanel({ total, selected, state, onExport }: ExportProps) {
  const [wanted, setWanted] = useState<ExportChoice>('filtered')
  // The selection can be emptied (another filter) after it was chosen.
  const choice = selected > 0 ? wanted : 'filtered'
  const running = state.kind === 'running'
  const label = {
    filtered: total === null ? ht('export.filtered') : ht('export.filtered_count', { formatted: formatCount(total) }),
    selected: selected > 0 ? ht('export.selected', { count: selected }) : ht('export.selectedNone'),
  }
  return (
    <Panel title={ht('export.title')} icon={<Download size={18} aria-hidden="true" />} className="hub__export print-hidden">
      <p className="hub__note">{ht('export.intro')}</p>
      <fieldset className="hub__export-choices">
        <legend className="field__label">{ht('export.what')}</legend>
        {(['filtered', 'selected'] as const).map((option) => (
          <label key={option}>
            <input
              type="radio"
              name="export-choice"
              value={option}
              checked={choice === option}
              disabled={option === 'selected' && selected === 0}
              onChange={() => setWanted(option)}
            />
            {label[option]}
          </label>
        ))}
      </fieldset>
      <p className="hub__muted hub__note">{ht('export.columns')}</p>
      <button type="button" className="button button--primary" disabled={running || (choice === 'filtered' && total === 0)} onClick={() => onExport(choice)}>
        <Download size={16} aria-hidden="true" />
        {running ? ht('export.running') : ht('export.button')}
      </button>
    </Panel>
  )
}
