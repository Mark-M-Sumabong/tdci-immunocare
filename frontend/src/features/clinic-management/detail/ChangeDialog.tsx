import type { ReactNode } from 'react'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { ct } from '../clinicText.ts'
import type { ClinicServices } from '../services/index.ts'
import type { ClinicDetail } from '../types.ts'
import { ImpactNotice } from './ImpactNotice.tsx'
import { needsALook, type ClinicChangeState } from './useClinicChange.ts'

/** What every dialog that changes a clinic gets. */
export type ChangeDialogProps = {
  detail: ClinicDetail
  service: ClinicServices
  onClose: () => void
  /** With what to tell the user. */
  onSaved: (message: string) => void
  onOutdated: () => void
}

type Props = {
  title: string
  description?: ReactNode
  submitLabel?: string
  size?: 'default' | 'wide'
  change: ClinicChangeState
  onSubmit: () => void
  onClose: () => void
  children?: ReactNode
}

/** The frame of a change: its errors, what it affects, and the tick that saving then needs. */
export function ChangeDialog({ title, description, submitLabel, size, change, onSubmit, onClose, children }: Props) {
  const { busy, text, outdated, impact, agreed, setAgreed } = change
  const shown = impact && needsALook(impact) ? impact : null
  return (
    <FormDialog
      title={title}
      description={description}
      submitLabel={shown ? ct('change.saveAnyway') : (submitLabel ?? ct('change.save'))}
      cancelLabel={ct('change.cancel')}
      busyLabel={ct('change.busy')}
      busy={busy}
      error={text}
      size={size}
      submitDisabled={outdated || (shown !== null && shown.affected > 0 && !agreed)}
      onSubmit={onSubmit}
      onClose={onClose}
    >
      {children}
      <div role="status">{shown ? <ImpactNotice impact={shown} agreed={agreed} onAgree={setAgreed} disabled={busy} /> : null}</div>
    </FormDialog>
  )
}
