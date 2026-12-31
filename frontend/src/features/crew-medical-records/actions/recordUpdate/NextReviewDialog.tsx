import { useState } from 'react'
import { TextField } from '../../../../components/form/TextField.tsx'
import { FormDialog } from '../../../../components/FormDialog.tsx'
import { addDays } from '../../../../components/calendar/calendarDates.ts'
import { localToday } from '../../../medical-requests/tracking/hub/hubQuery.ts'
import type { RecordUpdatesService } from '../../services/recordUpdates.ts'
import type { NextReview } from './types.ts'
import { upt } from './updateForm.ts'
import { fieldErrorsOf, updateProblem } from './updateProblem.ts'

type NextReviewDialogProps = {
  crew: { crewId: number; name: string }
  review: NextReview | null
  service: Pick<RecordUpdatesService, 'setNextReview'>
  onClose: () => void
  onSaved: (review: NextReview, text: string) => void
}

/** When the record should be looked at again (E8). It changes neither compliance nor readiness. */
export function NextReviewDialog({ crew, review, service, onClose, onSaved }: NextReviewDialogProps) {
  const tomorrow = addDays(localToday(), 1)
  const [date, setDate] = useState(review?.date ?? '')
  const [busy, setBusy] = useState(false)
  const [wrong, setWrong] = useState<string | undefined>()
  const [problem, setProblem] = useState<string | null>(null)

  const save = async (next: string | null) => {
    setBusy(true)
    setProblem(null)
    setWrong(undefined)
    try {
      onSaved(await service.setNextReview(crew.crewId, next, review?.version ?? null), upt(next ? 'nextReview.saved' : 'nextReview.cleared'))
    } catch (error) {
      setBusy(false)
      const field = fieldErrorsOf(error)?.date?.[0]
      setWrong(field)
      setProblem(field ? null : updateProblem(error).text)
    }
  }
  return (
    <FormDialog
      title={upt('nextReview.title')}
      description={upt('nextReview.text', { name: crew.name })}
      submitLabel={upt('nextReview.save')}
      cancelLabel={upt('nextReview.cancel')}
      busyLabel={upt('nextReview.busy')}
      busy={busy}
      error={problem}
      onClose={onClose}
      onSubmit={() => {
        if (!date) setWrong(upt('nextReview.missing'))
        else if (date < tomorrow) setWrong(upt('nextReview.past'))
        else void save(date)
      }}
      extraActions={
        review?.date ? (
          <button type="button" className="button" disabled={busy} onClick={() => void save(null)}>
            {upt('nextReview.clear')}
          </button>
        ) : undefined
      }
    >
      <TextField id="nextReviewDate" type="date" label={upt('nextReview.date')} min={tomorrow} value={date} disabled={busy} onChange={setDate} error={wrong} />
    </FormDialog>
  )
}
