import type { StatusTone } from '../../../../components/feedback/StatusBadge.tsx'
import { formatDate } from '../../../../utils/format.ts'
import { codeText } from '../../hub/recordsText.ts'
import type { RecordUpdate, UpdateStatus } from './types.ts'
import { subjectName, upt } from './updateForm.ts'

export const UPDATE_STATUS_TONES: Record<UpdateStatus, StatusTone> = {
  draft: 'neutral',
  'pending-approval': 'info',
  applied: 'success',
  rejected: 'danger',
  withdrawn: 'neutral',
}

/** Columns and words of the comparison, shared with the review and the result. */
export const changeTexts = () => ({
  columns: { field: upt('information.columns.field'), current: upt('information.columns.current'), updated: upt('information.columns.updated') },
  changedText: upt('information.changed'),
})

/** What was asked for, as rows of a card. */
export function requestRows(update: RecordUpdate) {
  const { deployment } = update
  return [
    { id: 'type', label: upt('request.type'), value: upt(`types.${update.type}`) },
    { id: 'record', label: upt('review.record'), value: subjectName(update) },
    { id: 'reason', label: upt('request.reason'), value: update.reasonName },
    { id: 'neededBy', label: upt('request.neededBy'), value: update.neededBy ? formatDate(update.neededBy) : null },
    { id: 'priority', label: upt('request.priority'), value: codeText('actions.update.priorities', update.priority) },
    ...(deployment
      ? [
          {
            id: 'deployment',
            label: upt('request.deployment'),
            value: upt('request.deploymentOption', { vessel: deployment.vessel, assignment: codeText('assignment', deployment.assignment), date: formatDate(deployment.joiningDate) }),
          },
        ]
      : []),
  ]
}
