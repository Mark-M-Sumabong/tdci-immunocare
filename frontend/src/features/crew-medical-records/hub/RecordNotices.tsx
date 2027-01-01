import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { formatDate } from '../../../utils/format.ts'
import { formatMoment } from '../../medical-requests/create/format.ts'
import type { CrewRecordRow, OpenRecordUpdate, RecordPreview } from '../types.ts'
import type { CloseUpdate } from './CloseUpdateDialog.tsx'
import type { RecordRights } from './recordRights.ts'
import { ht, rt } from './recordsText.ts'

type RecordNoticesProps = {
  crew: CrewRecordRow | null
  /** Null while the record loads. */
  value: RecordPreview | null
  rights: RecordRights
  onCloseUpdate: (close: CloseUpdate) => void
  onSetReview: (crew: CrewRecordRow, review: RecordPreview['nextReview']) => void
}

/** What is going on with the record: an update that waits, the next review, and an open request. */
export function RecordNotices({ crew, value, rights, onCloseUpdate, onSetReview }: RecordNoticesProps) {
  const update = value?.updateRequest ?? null
  const review = value?.nextReview ?? null
  return (
    <>
      {crew?.updatePending ? <p className="hub__muted">{ht('preview.updatePending')}</p> : null}
      {value && crew && (review?.date || rights.edit) ? (
        <p className="records__review">
          {review?.date ? ht('preview.nextReview', { date: formatDate(review.date) }) : ht('preview.noNextReview')}{' '}
          {review?.due ? <StatusBadge label={ht('table.reviewDue')} tone="warning" /> : null}
          {rights.edit ? (
            <button type="button" className="button button--small" onClick={() => onSetReview(crew, review)}>
              {rt('actions.update.complete.setReview')}
            </button>
          ) : null}
        </p>
      ) : null}
      {update ? <UpdateNotice update={update} canFulfil={rights.edit} onClose={onCloseUpdate} /> : null}
    </>
  )
}

function UpdateNotice({ update, canFulfil, onClose }: { update: OpenRecordUpdate; canFulfil: boolean; onClose: (close: CloseUpdate) => void }) {
  return (
    <InfoCallout tone="info" title={ht('update.open')}>
      <p>
        {ht('update.openText', { reason: update.reasonName, assignee: update.assigneeName, by: update.requestedByName, date: formatMoment(update.requestedAt) })}
        {update.dueDate ? ` ${ht('update.due', { date: formatDate(update.dueDate) })}` : null}
      </p>
      {canFulfil || update.canCancel ? (
        <div className="records__badges">
          {canFulfil ? (
            <button type="button" className="button button--small" onClick={() => onClose({ how: 'fulfil', id: update.id, version: update.version })}>
              {ht('update.fulfil')}
            </button>
          ) : null}
          {update.canCancel ? (
            <button type="button" className="button button--small" onClick={() => onClose({ how: 'cancel', id: update.id, version: update.version })}>
              {ht('update.cancelRequest')}
            </button>
          ) : null}
        </div>
      ) : null}
    </InfoCallout>
  )
}
