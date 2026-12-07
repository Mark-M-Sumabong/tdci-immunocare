import { useId } from 'react'
import { VerticalTimeline, type VerticalTimelineItem } from '../../../../../components/feedback/VerticalTimeline.tsx'
import { t } from '../../../../../i18n/i18n.ts'
import type { SubmissionConfirmation } from '../../../types/medicalRequest.ts'
import { formatMoment } from '../../format.ts'

/**
 * "Next Steps": the API's timeline (built from the status history and the milestone config, section 14.13) with the
 * browser's texts for each milestone key, so the future detail page can reuse it.
 */
export function NextStepsTimeline({ timeline }: { timeline: SubmissionConfirmation['timeline'] }) {
  const headingId = useId()
  const items: VerticalTimelineItem[] = timeline.map((milestone) => ({
    id: milestone.key,
    label: t(`medicalRequests.create.submit.timeline.milestones.${milestone.key}.label`),
    description: t(`medicalRequests.create.submit.timeline.milestones.${milestone.key}.description`),
    state: milestone.state,
    time: milestone.at ? <time dateTime={milestone.at}>{formatMoment(milestone.at)}</time> : undefined,
  }))

  return (
    <section className="next-steps" aria-labelledby={headingId}>
      <h3 id={headingId} className="review-attach__heading">
        {t('medicalRequests.create.submit.timeline.title')}
      </h3>
      <VerticalTimeline
        items={items}
        labelledBy={headingId}
        stateText={{
          completed: t('medicalRequests.create.submit.timeline.state.completed'),
          current: t('medicalRequests.create.submit.timeline.state.current'),
          upcoming: t('medicalRequests.create.submit.timeline.state.upcoming'),
        }}
      />
    </section>
  )
}
