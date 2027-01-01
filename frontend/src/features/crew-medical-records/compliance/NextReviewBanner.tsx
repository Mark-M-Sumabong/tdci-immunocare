import { CalendarCheck } from 'lucide-react'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { formatDate } from '../../../utils/format.ts'
import { ct } from './complianceText.ts'
import type { ReviewTask } from './types.ts'

type NextReviewBannerProps = {
  review: ReviewTask
  busy: boolean
  onShow: () => void
  onClose: (how: 'complete' | 'cancel') => void
}

/** The earliest open review. Only a reviewer, or whoever scheduled it, can close it. */
export function NextReviewBanner({ review, busy, onShow, onClose }: NextReviewBannerProps) {
  const date = formatDate(review.dueOn)
  return (
    <InfoCallout
      tone={review.overdue ? 'warning' : 'info'}
      icon={<CalendarCheck size={18} />}
      title={ct(review.overdue ? 'review.overdue' : 'review.next', { date })}
      className="compliance__review"
    >
      <p>{ct('review.by', { names: review.reviewers.join(', ') })}</p>
      {review.notes ? <p>{review.notes}</p> : null}
      <div className="records__badges print-hidden">
        <button type="button" className="button button--small" onClick={onShow}>
          {ct('review.show')}
        </button>
        {review.canClose ? (
          <>
            <button type="button" className="button button--small" disabled={busy} onClick={() => onClose('complete')}>
              {ct('review.complete')}
            </button>
            <button type="button" className="button button--small" disabled={busy} onClick={() => onClose('cancel')}>
              {ct('review.drop')}
            </button>
          </>
        ) : null}
      </div>
    </InfoCallout>
  )
}
