import { TextareaWithCounter } from '../../../../../components/form/TextareaWithCounter.tsx'
import { dt } from '../../../detail/detailText.ts'
import { TRACKING_NOTE_MAX } from '../../types.ts'
import { ft } from '../flowText.ts'

type NoteFieldProps = { value: string; onChange: (value: string) => void; error?: string; disabled: boolean }

/** The optional note of an assignment or a reminder, with the warning about medical details. */
export function NoteField({ value, onChange, error, disabled }: NoteFieldProps) {
  return (
    <TextareaWithCounter
      label={ft('actions.note')}
      value={value}
      onChange={onChange}
      maxLength={TRACKING_NOTE_MAX}
      rows={3}
      hint={ft('actions.noteHint')}
      error={error}
      disabled={disabled}
      formatCount={(used, max) => dt('decision.count', { used, max })}
      formatRemaining={(count) => dt('decision.remaining', { count })}
    />
  )
}
