import { ListChecks } from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { ProgressMeter } from '../../../components/feedback/ProgressMeter.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { formatMoment } from '../create/format.ts'
import { procedureStatusLabel, procedureStatusTone } from '../statusConfig.ts'
import type { ExaminationProgress } from '../types/requestDetail.ts'
import { dt } from './detailText.ts'

// The Medical Examination stage's cards (medical-request-detail.md, section 11.3 and M4).

/**
 * Examination Progress: "{done} of {total} tests complete" with each test's status, its completed time or waive
 * reason. Never a result: those stay in the clinic's reports. The evaluation isn't counted; it is recorded with the
 * results.
 */
export function ExaminationProgressCard({ progress }: { progress: ExaminationProgress }) {
  const text = (key: string, options?: Record<string, unknown>) => dt(`overview.examinationProgress.${key}`, options)
  return (
    <Panel title={text('title')} icon={<ListChecks size={18} aria-hidden="true" />}>
      {progress.procedures.length === 0 ? (
        <p className="request-overview__empty">{text('none')}</p>
      ) : (
        <>
          <ProgressMeter
            value={progress.done}
            max={progress.total}
            label={text('label')}
            text={text('summary', { done: progress.done, total: progress.total })}
          />
          <ul className="procedure-list" aria-label={text('listLabel')}>
            {progress.procedures.map((procedure) => {
              const detail =
                procedure.kind === 'Evaluation'
                  ? text('evaluation')
                  : procedure.status === 'Completed' && procedure.completedAt
                    ? text('completedAt', { time: formatMoment(procedure.completedAt) })
                    : procedure.status === 'Waived' && procedure.waiveReason
                      ? text('waived', { reason: procedure.waiveReason })
                      : null
              return (
                <li key={procedure.id} className="procedure-list__item">
                  <span className="procedure-list__text">
                    <span className="procedure-list__name">
                      {procedure.name}
                      {procedure.conditional ? <span className="procedure-list__conditional"> {text('conditional')}</span> : null}
                    </span>
                    {detail ? <span className="procedure-list__detail">{detail}</span> : null}
                  </span>
                  <StatusBadge label={procedureStatusLabel(procedure.status)} tone={procedureStatusTone(procedure.status)} />
                </li>
              )
            })}
          </ul>
        </>
      )}
    </Panel>
  )
}
