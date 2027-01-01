import type { ClinicServices } from '../services/index.ts'
import { ct } from '../clinicText.ts'
import type { ClinicDetail } from '../types.ts'

/** What a tab with editing gets. */
export type ClinicTabProps = {
  detail: ClinicDetail
  canManage: boolean
  /** The clinic is loading again. */
  busy: boolean
  service: ClinicServices
  /** With what to tell the user. */
  onSaved: (message: string) => void
  onOutdated: () => void
}

/** The small button in a card's title row. `label` says what it edits. */
export function CardAction({ text = ct('change.edit'), label, disabled, onClick }: { text?: string; label: string; disabled: boolean; onClick: () => void }) {
  return (
    <button type="button" className="panel-link" aria-label={label} disabled={disabled} onClick={onClick}>
      {text}
    </button>
  )
}
